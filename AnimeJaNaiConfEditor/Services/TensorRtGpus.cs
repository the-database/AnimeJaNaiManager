using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace AnimeJaNaiConfEditor.Services
{
    // What `AnimeJaNaiUpdater --components --json` says about this PC's NVIDIA GPUs, for TensorRT:
    // Nvidia is whether one can run TensorRT; Gpus are those (name, Vulkan/CUDA device UUID), for
    // the TensorRT GPU choice; TooOld names the NVIDIA GPUs too old for TensorRT, e.g.
    // "NVIDIA GeForce GTX 1080 (compute 6.1)". Computes are the compute capabilities of the GPUs that
    // can run TensorRT (gpu.sm, one per GPU generation; (0, 0) when NVML couldn't tell).
    public sealed record TensorRtGpuReport(bool Nvidia, string Name, IReadOnlyList<(string Name, string Uuid)> Gpus,
                                           IReadOnlyList<string> TooOld)
    {
        public IReadOnlyList<(int Major, int Minor)> Computes { get; init; } = [];
    }

    // What the CUDA backend can do on this PC (the same table in every JaNai app):
    // Full: TensorRT is installed; the built-in CUDA kernels run what they can, TensorRT the rest.
    // NativeOnly: no TensorRT, but a GPU runs the built-in CUDA kernels (compute 8.0+, aji_cuda
    //   installed); models they can't run fail.
    // NeedsTensorRt: no TensorRT and no GPU the built-in kernels run on (RTX 20 / GTX 16 series, a
    //   compute capability NVML couldn't tell, or a player without aji_cuda).
    // TooOld: only NVIDIA GPUs too old for CUDA upscaling. NoNvidia: no NVIDIA GPU.
    // Unknown: the GPU report hasn't arrived (or couldn't be read); nothing is decided on it.
    public enum CudaState { Unknown, Full, NativeOnly, NeedsTensorRt, TooOld, NoNvidia }

    public static class TensorRtGpus
    {
        // TensorRT needs compute capability 7.5+ (Turing: GeForce RTX 20 / GTX 16 series and newer):
        // the TensorRT 11 on CUDA 13 the mpv package ships supports nothing older, and aji's CUDA
        // kernels start at sm75. The trt-ptx pack can't help an older GPU (PTX only JIT-compiles
        // forward), so such a GPU counts as no NVIDIA GPU for TensorRT: DirectML. The updater applies
        // the same rule (mpv-AnimeJaNai AnimeJaNaiUpdater/GpuSupport.cs) and reports such GPUs in
        // `unsupported_gpus`; this reads that, and applies the rule itself to an updater from before
        // it, which counted every NVIDIA GPU.
        public static readonly (int Major, int Minor) TrtMinComputeCapability = (7, 5);

        // libaji's built-in CUDA kernels (aji_cuda) need compute capability 8.0+ (RTX 30 series and
        // newer); without TensorRT, CUDA upscaling needs such a GPU.
        public static readonly (int Major, int Minor) NativeMinComputeCapability = (8, 0);

        public static CudaState State(bool? nvidia, IReadOnlyList<(int Major, int Minor)> computes, bool tooOld,
                                      bool trtInstalled, bool nativeInstalled)
        {
            if (nvidia is null)
            {
                return CudaState.Unknown;
            }
            if (nvidia == false)
            {
                return tooOld ? CudaState.TooOld : CudaState.NoNvidia;
            }
            if (trtInstalled)
            {
                return CudaState.Full;
            }
            return nativeInstalled && NativeGpu(computes) ? CudaState.NativeOnly : CudaState.NeedsTensorRt;
        }

        // Whether one of these GPUs runs the built-in CUDA kernels (compute 8.0+).
        public static bool NativeGpu(IReadOnlyList<(int Major, int Minor)> computes) =>
            computes.Any(c => c.Major > NativeMinComputeCapability.Major ||
                (c.Major == NativeMinComputeCapability.Major && c.Minor >= NativeMinComputeCapability.Minor));

        // The NativeOnly notice: every RTX 30 and newer PC on the defaults sees it, so information, not
        // a push to install TensorRT.
        public const string NativeOnlyNotice =
            "CUDA runs on its built-in kernels. TensorRT is optional, only needed for custom models they can't run. " +
            "Add it from Components if you need it.";

        // The JSON object in the updater's `--components --json` output: its last line that starts
        // with '{'. An updater from before `notes` printed messages such as "This release's
        // component packs are unavailable (...)" on stdout ahead of it; null when there is none.
        public static string? ComponentsJson(string output) =>
            output.Split('\n', StringSplitOptions.TrimEntries).LastOrDefault(l => l.StartsWith('{'));

        // What the updater said while gathering the report (its `notes`, else the lines an older
        // updater printed ahead of the JSON), one message each.
        public static IReadOnlyList<string> Notes(JsonElement root, string output)
        {
            if (root.TryGetProperty("notes", out var n) && n.ValueKind == JsonValueKind.Array)
            {
                return [.. n.EnumerateArray().Select(e => e.GetString() ?? "").Where(s => s.Length > 0)];
            }
            return [.. output.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                             .Where(l => !l.StartsWith('{'))];
        }

        public static bool Capable(int major, int minor) =>
            major > TrtMinComputeCapability.Major ||
            (major == TrtMinComputeCapability.Major && minor >= TrtMinComputeCapability.Minor);

        // "sm86" -> (8, 6); null when it isn't one
        public static (int Major, int Minor)? ParseSm(string sm)
        {
            var d = sm.Trim();
            if (!d.StartsWith("sm", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }
            d = d[2..];
            if (d.Length < 2 || !d.All(char.IsAsciiDigit) || !int.TryParse(d[..^1], out int major))
            {
                return null;
            }
            return (major, d[^1] - '0');
        }

        public static TensorRtGpuReport Read(JsonElement root)
        {
            var gpu = root.GetProperty("gpu");
            bool nvidia = gpu.GetProperty("nvidia").GetBoolean();
            string name = gpu.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
            string sm = gpu.TryGetProperty("sm", out var s) ? s.GetString() ?? "" : "";
            var gpus = root.TryGetProperty("gpus", out var list) && list.ValueKind == JsonValueKind.Array
                ? list.EnumerateArray()
                    .Select(g => (Name: g.GetProperty("name").GetString() ?? "",
                                  Uuid: g.GetProperty("uuid").GetString() ?? ""))
                    .Where(g => g.Name.Length > 0 && g.Uuid.Length > 0)
                    .ToList()
                : [];
            var tooOld = new List<string>();
            if (root.TryGetProperty("unsupported_gpus", out var old) && old.ValueKind == JsonValueKind.Array)
            {
                foreach (var g in old.EnumerateArray())
                {
                    string gn = g.TryGetProperty("name", out var x) ? x.GetString() ?? "" : "";
                    string cc = g.TryGetProperty("compute", out var c) ? c.GetString() ?? "" : "";
                    tooOld.Add(cc.Length > 0 ? $"{gn} (compute {cc})" : gn);
                }
            }
            else if (nvidia && sm.Length > 0)
            {
                // an updater from before unsupported_gpus: every NVIDIA GPU is in gpu.sm. Only when
                // none can run TensorRT is it decided here (the names aren't per GPU generation).
                var sms = sm.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Select(ParseSm).ToList();
                if (sms.Count > 0 && sms.All(v => v is { } p && !Capable(p.Major, p.Minor)))
                {
                    tooOld.Add($"{name} (compute {string.Join(", ", sms.Select(v => $"{v!.Value.Major}.{v.Value.Minor}"))})");
                    nvidia = false;
                    name = "";
                    gpus = [];
                }
            }
            // the GPUs' generations, for the built-in CUDA kernels (compute 8.0+)
            var computes = nvidia
                ? sm.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Select(ParseSm).Where(v => v is not null).Select(v => v!.Value).ToList()
                : [];
            return new TensorRtGpuReport(nvidia, name, gpus, tooOld) { Computes = computes };
        }

        // Why CUDA can't run here, for the backend notice.
        public static string TooOldNotice(IReadOnlyList<string> tooOld) =>
            $"CUDA upscaling needs an NVIDIA GeForce RTX 20 / GTX 16 series or newer GPU (compute capability " +
            $"{TrtMinComputeCapability.Major}.{TrtMinComputeCapability.Minor}+); {string.Join(" and ", tooOld)} " +
            $"{(tooOld.Count == 1 ? "is" : "are")} too old for it.";

        // The Components tab's GPU line.
        public static string GpuText(TensorRtGpuReport r, bool directMl)
        {
            string old = string.Join(" and ", r.TooOld);
            if (r.Nvidia)
            {
                return r.TooOld.Count == 0
                    ? $"GPU: {r.Name}"
                    : $"GPU: {r.Name} ({old}: too old for CUDA upscaling, not used for it)";
            }
            if (r.TooOld.Count > 0)
            {
                return directMl
                    ? $"GPU: {old} — too old for CUDA upscaling, which needs a GeForce RTX 20 / GTX 16 series or newer GPU; the built-in DirectML engine runs on it"
                    : $"GPU: {old} — too old for CUDA upscaling, which needs a GeForce RTX 20 / GTX 16 series or newer GPU";
            }
            return "GPU: no NVIDIA device detected — the built-in DirectML engine covers AMD and Intel GPUs";
        }
    }
}
