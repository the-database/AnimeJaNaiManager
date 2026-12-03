// Which NVIDIA GPUs count for TensorRT, from the updater's --components --json, with and without
// its unsupported_gpus (an updater from before it counted every NVIDIA GPU), and what the CUDA backend
// can do with them (TensorRtGpus.State). Exits nonzero on failure.
using System.Text.Json;
using AnimeJaNaiConfEditor.Services;

int failures = 0;
void Check(bool ok, string what)
{
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
    if (!ok) failures++;
}
TensorRtGpuReport Read(string json)
{
    using var doc = JsonDocument.Parse(json);
    return TensorRtGpus.Read(doc.RootElement);
}

Check(TensorRtGpus.TrtMinComputeCapability == (7, 5), "the threshold is compute capability 7.5");
Check(!TensorRtGpus.Capable(6, 1) && !TensorRtGpus.Capable(7, 0) && TensorRtGpus.Capable(7, 5) && TensorRtGpus.Capable(12, 0),
    "Pascal and Volta are too old, Turing and newer aren't");
Check(TensorRtGpus.ParseSm("sm61") == (6, 1) && TensorRtGpus.ParseSm("sm120") == (12, 0) && TensorRtGpus.ParseSm("x") == null,
    "sm names");

// the updater with unsupported_gpus: a GTX 1080 alone
var r = Read("""{"gpu":{"nvidia":false,"sm":"","name":""},"gpus":[],"unsupported_gpus":[{"name":"NVIDIA GeForce GTX 1080","uuid":"a","compute":"6.1"}],"packs":[]}""");
Check(!r.Nvidia && r.Gpus.Count == 0, "GTX 1080: no NVIDIA GPU for TensorRT");
Check(r.TooOld.SequenceEqual(["NVIDIA GeForce GTX 1080 (compute 6.1)"]), "GTX 1080: named as too old");
Check(TensorRtGpus.TooOldNotice(r.TooOld) ==
      "CUDA upscaling needs an NVIDIA GeForce RTX 20 / GTX 16 series or newer GPU (compute capability 7.5+); " +
      "NVIDIA GeForce GTX 1080 (compute 6.1) is too old for it.", "the notice");
Check(TensorRtGpus.GpuText(r, true).Contains("DirectML engine runs on it"), "the GPU line on Windows");
Check(TensorRtGpus.GpuText(r, false).EndsWith("too old for CUDA upscaling, which needs a GeForce RTX 20 / GTX 16 series or newer GPU"), "the GPU line on Linux");
Check(r.Computes.Count == 0, "GTX 1080: no CUDA GPU generations");

// a mixed PC: only the old GPU is left out
r = Read("""{"gpu":{"nvidia":true,"sm":"sm86","name":"RTX 3080"},"gpus":[{"name":"RTX 3080","uuid":"b"}],"unsupported_gpus":[{"name":"GTX 1080","uuid":"a","compute":"6.1"}],"packs":[]}""");
Check(r.Nvidia && r.Gpus.Count == 1 && r.Gpus[0].Uuid == "b", "GTX 1080 + RTX 3080: TensorRT on the RTX 3080");
Check(TensorRtGpus.GpuText(r, true) == "GPU: RTX 3080 (GTX 1080 (compute 6.1): too old for CUDA upscaling, not used for it)", "the mixed GPU line");
Check(r.Computes.SequenceEqual([(8, 6)]), "GTX 1080 + RTX 3080: the RTX 3080's generation");

// an updater from before unsupported_gpus reported the GTX 1080 as an NVIDIA GPU
r = Read("""{"gpu":{"nvidia":true,"sm":"sm61","name":"GTX 1080"},"gpus":[{"name":"GTX 1080","uuid":"a"}],"packs":[]}""");
Check(!r.Nvidia && r.Gpus.Count == 0 && r.TooOld.SequenceEqual(["GTX 1080 (compute 6.1)"]), "older updater, GTX 1080: too old");
r = Read("""{"gpu":{"nvidia":true,"sm":"sm61, sm70","name":"GTX 1080 + V100"},"gpus":[],"packs":[]}""");
Check(!r.Nvidia && r.TooOld.SequenceEqual(["GTX 1080 + V100 (compute 6.1, 7.0)"]), "older updater, two old GPUs");
r = Read("""{"gpu":{"nvidia":true,"sm":"sm61, sm86","name":"GTX 1080 + RTX 3080"},"gpus":[],"packs":[]}""");
Check(r.Nvidia && r.TooOld.Count == 0, "older updater, mixed: TensorRT stays");
Check(r.Computes.SequenceEqual([(6, 1), (8, 6)]), "older updater, mixed: every generation it reported");
r = Read("""{"gpu":{"nvidia":true,"sm":"sm75","name":"GTX 1660"},"gpus":[],"packs":[]}""");
Check(r.Nvidia && r.TooOld.Count == 0 && TensorRtGpus.GpuText(r, true) == "GPU: GTX 1660", "GTX 1660 (7.5) runs TensorRT");
Check(r.Computes.SequenceEqual([(7, 5)]), "GTX 1660: sm75");
r = Read("""{"gpu":{"nvidia":true,"sm":"sm89, sm120","name":"RTX 4090 + RTX 5090"},"gpus":[],"unsupported_gpus":[],"packs":[]}""");
Check(r.Computes.SequenceEqual([(8, 9), (12, 0)]), "two generations");
r = Read("""{"gpu":{"nvidia":true,"sm":"sm00","name":"Some GPU"},"gpus":[],"unsupported_gpus":[],"packs":[]}""");
Check(r.Nvidia && r.Computes.SequenceEqual([(0, 0)]), "a compute capability NVML couldn't tell (sm00)");
r = Read("""{"gpu":{"nvidia":false,"sm":"","name":""},"packs":[]}""");
Check(!r.Nvidia && r.TooOld.Count == 0 && TensorRtGpus.GpuText(r, true).Contains("no NVIDIA device"), "no NVIDIA GPU");

// the JSON line and the notes: an updater from before `notes` printed a message ahead of the JSON
const string Old = "This release's component packs are unavailable (404); RIFE can't be installed.\r\n" +
                   """{"gpu":{"nvidia":false,"sm":"","name":""},"packs":[]}""" + "\r\n";
var json = TensorRtGpus.ComponentsJson(Old);
Check(json == """{"gpu":{"nvidia":false,"sm":"","name":""},"packs":[]}""", "the JSON line after a message");
using (var doc = JsonDocument.Parse(json!))
{
    Check(TensorRtGpus.Notes(doc.RootElement, Old).SequenceEqual(["This release's component packs are unavailable (404); RIFE can't be installed."]),
        "an older updater's message is a note");
}
const string New = """{"gpu":{"nvidia":false,"sm":"","name":""},"packs":[],"notes":["Couldn't set this copy's runtime folder; it uses the shared one."]}""" + "\n";
using (var doc = JsonDocument.Parse(TensorRtGpus.ComponentsJson(New)!))
{
    Check(TensorRtGpus.Notes(doc.RootElement, New).SequenceEqual(["Couldn't set this copy's runtime folder; it uses the shared one."]),
        "the updater's notes");
}
using (var doc = JsonDocument.Parse("""{"packs":[],"notes":[]}"""))
{
    Check(TensorRtGpus.Notes(doc.RootElement, """{"packs":[],"notes":[]}""").Count == 0, "no notes");
}
Check(TensorRtGpus.ComponentsJson("Updater error: boom\n") == null, "no JSON line");

// What CUDA can do: State(nvidia, computes, tooOld, trtInstalled, nativeInstalled)
Check(TensorRtGpus.NativeMinComputeCapability == (8, 0), "the built-in CUDA kernels need compute capability 8.0");
(int, int)[] sm75 = [(7, 5)], sm80 = [(8, 0)], sm86 = [(8, 6)], sm120 = [(12, 0)], mixed = [(7, 5), (8, 9)], unknown = [(0, 0)], none = [];
foreach (var (nvidia, computes, tooOld, trt, native, expected, what) in new (bool?, (int, int)[], bool, bool, bool, CudaState, string)[]
{
    // the GPU report hasn't arrived: whatever is on disk, nothing is decided
    (null, none, false, false, false, CudaState.Unknown, "no GPU report, nothing installed"),
    (null, none, false, true, true, CudaState.Unknown, "no GPU report, everything installed"),
    (null, none, true, false, true, CudaState.Unknown, "no GPU report (a stale too-old flag)"),
    // TensorRT installed: everything runs
    (true, sm75, false, true, false, CudaState.Full, "RTX 20 with TensorRT"),
    (true, sm75, false, true, true, CudaState.Full, "RTX 20 with TensorRT and aji_cuda"),
    (true, sm86, false, true, true, CudaState.Full, "RTX 30 with TensorRT"),
    (true, unknown, false, true, false, CudaState.Full, "unknown compute with TensorRT"),
    (true, none, false, true, false, CudaState.Full, "an updater without gpu.sm, TensorRT installed"),
    // no TensorRT: the built-in kernels on 8.0+, when the player has them
    (true, sm80, false, false, true, CudaState.NativeOnly, "A100-class 8.0 without TensorRT"),
    (true, sm86, false, false, true, CudaState.NativeOnly, "RTX 30 without TensorRT"),
    (true, sm120, false, false, true, CudaState.NativeOnly, "RTX 50 without TensorRT"),
    (true, mixed, false, false, true, CudaState.NativeOnly, "RTX 20 + RTX 40 without TensorRT: the RTX 40 runs it"),
    (true, sm86, false, false, false, CudaState.NeedsTensorRt, "RTX 30 without TensorRT, player without aji_cuda"),
    (true, sm75, false, false, true, CudaState.NeedsTensorRt, "RTX 20 / GTX 16 without TensorRT"),
    (true, unknown, false, false, true, CudaState.NeedsTensorRt, "unknown compute without TensorRT (as before)"),
    (true, none, false, false, true, CudaState.NeedsTensorRt, "an updater without gpu.sm, no TensorRT (as before)"),
    // no NVIDIA GPU that can run CUDA
    (false, none, true, false, true, CudaState.TooOld, "only a GTX 1080"),
    (false, none, true, true, true, CudaState.TooOld, "only a GTX 1080, TensorRT installed anyway"),
    (false, none, false, false, true, CudaState.NoNvidia, "no NVIDIA GPU"),
    (false, none, false, true, true, CudaState.NoNvidia, "no NVIDIA GPU, TensorRT installed anyway"),
})
{
    var got = TensorRtGpus.State(nvidia, computes, tooOld, trt, native);
    Check(got == expected, $"state: {what} -> {expected} (got {got})");
}
// from the report as the Manager reads it
r = Read("""{"gpu":{"nvidia":true,"sm":"sm89","name":"RTX 4070"},"gpus":[{"name":"RTX 4070","uuid":"c"}],"unsupported_gpus":[],"packs":[]}""");
Check(TensorRtGpus.State(r.Nvidia, r.Computes, r.TooOld.Count > 0, false, true) == CudaState.NativeOnly, "report: RTX 4070 without TensorRT runs the built-in kernels");
r = Read("""{"gpu":{"nvidia":false,"sm":"","name":""},"gpus":[],"unsupported_gpus":[{"name":"GTX 1080","uuid":"a","compute":"6.1"}],"packs":[]}""");
Check(TensorRtGpus.State(r.Nvidia, r.Computes, r.TooOld.Count > 0, false, true) == CudaState.TooOld, "report: GTX 1080 is too old");

Console.WriteLine(failures == 0 ? "tensorrt gpu tests passed" : $"{failures} failed");
return failures == 0 ? 0 : 1;
