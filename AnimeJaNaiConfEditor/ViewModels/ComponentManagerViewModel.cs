using Avalonia.Collections;
using Avalonia.Threading;
using ReactiveUI;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

namespace AnimeJaNaiConfEditor.ViewModels
{
    // One installable component pack (TensorRT runtime, per-GPU-generation kernels, RIFE
    // models), as reported by `AnimeJaNaiUpdater.exe --components --json`.
    public class ComponentItem : ViewModelBase
    {
        public string Name { get; init; } = "";
        public long Bytes { get; init; }
        public bool Installed { get; init; }
        public bool Recommended { get; init; }
        // Matched to this PC but off by default (the updater's `optional`): TensorRT on a GPU that
        // runs the built-in CUDA kernels (RTX 30 and newer) while it isn't installed. Listed, so it
        // can be installed, but neither recommended nor offered by setup.
        public bool Optional { get; init; }
        public bool Preselect { get; init; }
        // The user turned this pack down (the updater's `declined`; absent in older updaters): it is
        // not offered by setup again until they install it themselves.
        public bool Declined { get; init; }
        // For the TensorRT runtime's description: the NVIDIA GPUs it is for (the updater's gpu.name),
        // and whether one of them runs the built-in CUDA kernels without it (compute 8.0+).
        public string GpuName { get; init; } = "";
        public bool CudaNativeGpu { get; init; }

        private bool _selected;
        public bool Selected
        {
            get => _selected;
            set => this.RaiseAndSetIfChanged(ref _selected, value);
        }

        // The TensorRT group: the runtime, its engine-builder kernel packs (trt-sm*, trt-ptx) and
        // TensorRT-RTX. Turning TensorRT down turns down the whole group.
        public static bool InTensorRtGroup(string name) =>
            name.StartsWith("trt-", StringComparison.Ordinal) || name.StartsWith("trtrtx", StringComparison.Ordinal);

        public string SizeText => $"{Bytes / 1048576:N0} MB";

        public string StateText => Installed ? "installed" : "optional";

        // accent-tagged in the UI instead of pre-checked: recommendations should
        // be visible, not pre-decided. TensorRT on a GPU that runs the built-in CUDA kernels
        // (RTX 30 and newer) is optional (not recommended) until it's installed, so it isn't tagged there.
        public bool HighlightRecommended => Recommended && !Installed;

        // The tag's text: TensorRT is what CUDA needs on an RTX 20 / GTX 16 series PC.
        public string HighlightText => InTensorRtGroup(Name) && !CudaNativeGpu ? "required for this PC" : "recommended for this PC";

        public string Title => Name switch
        {
            "trt-runtime" => "TensorRT runtime",
            "rife" => "RIFE interpolation models",
            "trt-ptx" => "TensorRT kernels: other NVIDIA GPUs",
            _ when Name.StartsWith("trt-sm") => $"TensorRT kernels: {SmFamily(Name[6..])}",
            _ => Name,
        };

        public string Description => Name switch
        {
            "trt-runtime" => TrtDescription,
            "rife" => "Frame interpolation (e.g. 24 → 48 fps). Not needed if you only upscale.",
            "trt-ptx" => "Fallback kernels for NVIDIA GPUs without a dedicated kernel pack. First engine build is slower.",
            _ when Name.StartsWith("trt-sm") => "Engine-builder kernels matched to this GPU generation. Only needed on these GPUs.",
            _ => "",
        };

        // On RTX 30 and newer the built-in CUDA kernels run every default model, so TensorRT is
        // optional there (only custom models they can't run need it); RTX 20 / GTX 16 series GPUs
        // need it for CUDA upscaling at all.
        private string TrtDescription
        {
            get
            {
                string gpu = GpuName.Length > 0 ? GpuName : "this GPU";
                if (CudaNativeGpu)
                {
                    return $"Optional on {gpu}. Only needed for custom models the built-in CUDA kernels can't run.";
                }
                return OperatingSystem.IsWindows()
                    ? $"Required for NVIDIA upscaling on {gpu} (RTX 20 / GTX 16 series); without it upscaling uses the slower DirectML engine."
                    : $"Required for NVIDIA upscaling on {gpu} (RTX 20 / GTX 16 series); without it this GPU can't upscale on CUDA.";
            }
        }

        private static string SmFamily(string sm) => sm switch
        {
            "75" => "GeForce RTX 20 series (Turing)",
            "80" or "86" => "GeForce RTX 30 series (Ampere)",
            "89" => "GeForce RTX 40 series (Ada)",
            "90" => "Hopper",
            "100" or "120" => "GeForce RTX 50 series (Blackwell)",
            _ => $"sm{sm}",
        };
    }

    // Detects, installs, and removes component packs by shelling out to the updater, which
    // owns all pack logic (release lookup, NVML GPU detection, components.json bookkeeping).
    public class ComponentManagerViewModel : ViewModelBase
    {
        // The Linux package ships the updater without an extension. Settable for tests.
        public static string UpdaterPath { get; set; } = Path.Combine(MainWindowViewModel.RootDir,
            OperatingSystem.IsWindows() ? "AnimeJaNaiUpdater.exe" : "AnimeJaNaiUpdater");

        public bool UpdaterFound => File.Exists(UpdaterPath);

        public AvaloniaList<ComponentItem> Packs { get; } = [];

        // GPU identity from the engine's NVML detection: whether an NVIDIA GPU can run TensorRT
        // (one too old for it doesn't count: Services.TensorRtGpus); null until a refresh has
        // completed (callers fall back to disk-state-only behavior).
        public bool? GpuNvidia { get; private set; }

        // The NVIDIA GPUs too old for TensorRT ("NVIDIA GeForce GTX 1080 (compute 6.1)"), for the
        // backend notice. Empty until a refresh completes.
        public IReadOnlyList<string> TensorRtTooOld { get; private set; } = [];

        // The compute capabilities of the NVIDIA GPUs that can run CUDA (one per GPU generation), for
        // whether one runs the built-in CUDA kernels. Empty until a refresh completes.
        public IReadOnlyList<(int Major, int Minor)> NvidiaComputes { get; private set; } = [];

        public bool TrtPackAvailable { get; private set; }

        // Each NVIDIA GPU (name, Vulkan/CUDA device UUID), in NVML's order, for the TensorRT GPU
        // choice. Empty until a refresh completes, without an NVIDIA GPU, and with an updater from
        // before the list.
        public IReadOnlyList<(string Name, string Uuid)> NvidiaGpus { get; private set; } = [];

        // Raised on the UI thread after every refresh (including after Apply),
        // so the Profiles tab can re-derive its component awareness.
        public event Action? Refreshed;

        private string _gpuText = "Detecting hardware...";
        public string GpuText
        {
            get => _gpuText;
            set => this.RaiseAndSetIfChanged(ref _gpuText, value);
        }

        private string _statusLine = "";
        public string StatusLine
        {
            get => _statusLine;
            set => this.RaiseAndSetIfChanged(ref _statusLine, value);
        }

        // The status line is a failure to act on (shown in the warning color), not progress.
        private bool _statusIsError;
        public bool StatusIsError
        {
            get => _statusIsError;
            set
            {
                this.RaiseAndSetIfChanged(ref _statusIsError, value);
                this.RaisePropertyChanged(nameof(StatusIsInfo));
            }
        }

        public bool StatusIsInfo => !StatusIsError;

        private bool _setupNeeded;
        public bool SetupNeeded
        {
            get => _setupNeeded;
            set => this.RaiseAndSetIfChanged(ref _setupNeeded, value);
        }

        private bool _isBusy;
        public bool IsBusy
        {
            get => _isBusy;
            set
            {
                this.RaiseAndSetIfChanged(ref _isBusy, value);
                this.RaisePropertyChanged(nameof(NotBusy));
            }
        }

        public bool NotBusy => !IsBusy;

        private bool _loadFailed;
        public bool LoadFailed
        {
            get => _loadFailed;
            set => this.RaiseAndSetIfChanged(ref _loadFailed, value);
        }

        // Populates the pack list. Recommended-but-missing packs come back pre-checked, so
        // first-time setup is "uncheck what you don't want, click Apply". keepStatus: leave a
        // failure from the change that just ran on screen instead of replacing it.
        public async Task RefreshAsync(bool keepStatus = false)
        {
            if (!UpdaterFound)
            {
                GpuText = $"{Path.GetFileName(UpdaterPath)} not found next to the install - component management unavailable.";
                LoadFailed = true;
                return;
            }

            IsBusy = true;
            if (!keepStatus)
            {
                StatusIsError = false;
                StatusLine = "Checking installed components...";
            }
            try
            {
                var (exitCode, output) = await RunUpdaterAsync("--components --json", null);
                if (exitCode != 0)
                {
                    throw new InvalidOperationException(output.Trim());
                }

                using var doc = JsonDocument.Parse(Services.TensorRtGpus.ComponentsJson(output)
                    ?? throw new InvalidOperationException(LastLine(output)));
                var root = doc.RootElement;
                var notes = Services.TensorRtGpus.Notes(root, output);
                var report = Services.TensorRtGpus.Read(root);
                ApplyGpuReport(report);
                bool cudaNativeGpu = report.Nvidia && Services.TensorRtGpus.NativeGpu(report.Computes);

                // The packs the user turned down (`declined`; absent = false). TensorRT is one choice:
                // a declined trt-runtime declines the whole TensorRT group, whichever packs carry the mark.
                var declined = root.GetProperty("packs").EnumerateArray()
                    .Where(e => e.TryGetProperty("declined", out var d) && d.ValueKind == JsonValueKind.True)
                    .Select(e => e.GetProperty("name").GetString() ?? "")
                    .ToHashSet();
                if (declined.Contains("trt-runtime"))
                {
                    declined.UnionWith(root.GetProperty("packs").EnumerateArray()
                        .Select(e => e.GetProperty("name").GetString() ?? "")
                        .Where(ComponentItem.InTensorRtGroup));
                }

                // TensorRT is off by default on a GPU that runs the built-in CUDA kernels (RTX 30 and
                // newer) until it's installed: the updater says so per pack (`optional`); an updater
                // from before it marks those packs recommended, so that's worked out here the same way.
                bool trtInstalled = root.GetProperty("packs").EnumerateArray()
                    .Any(e => e.GetProperty("name").GetString() == "trt-runtime" && e.GetProperty("installed").GetBoolean());

                Packs.Clear();
                foreach (var e in root.GetProperty("packs").EnumerateArray())
                {
                    string name = e.GetProperty("name").GetString() ?? "";
                    bool installed = e.GetProperty("installed").GetBoolean();
                    bool recommended = e.GetProperty("recommended").GetBoolean();
                    bool optional = e.TryGetProperty("optional", out var opt)
                        ? opt.ValueKind == JsonValueKind.True
                        : cudaNativeGpu && recommended && ComponentItem.InTensorRtGroup(name) && !trtInstalled;
                    var item = new ComponentItem
                    {
                        Name = name,
                        Bytes = e.GetProperty("bytes").GetInt64(),
                        Installed = installed,
                        Recommended = recommended && !optional,
                        Optional = optional,
                        Preselect = (e.TryGetProperty("preselect", out var pre)
                            ? pre.GetBoolean() : installed || recommended) && !(optional && !installed),
                        Declined = declined.Contains(e.GetProperty("name").GetString() ?? ""),
                        GpuName = report.Name,
                        CudaNativeGpu = cudaNativeGpu,
                    };
                    // Only what this machine uses (recommended), has (installed, so a
                    // full install can be slimmed), or can choose (optional, rife). Kernel packs
                    // for other GPU generations and the TensorRT stack on non-NVIDIA
                    // boxes are irrelevant here; the updater CLI still lists everything.
                    if (!item.Installed && !item.Recommended && !item.Optional && !item.Preselect &&
                        item.Name != "rife")
                    {
                        continue;
                    }
                    // checked = currently installed (the checkbox is desired state);
                    // recommended items are highlighted, never pre-checked
                    item.Selected = item.Installed;
                    Packs.Add(item);
                }

                TrtPackAvailable = Packs.Any(p => p.Name == "trt-runtime");
                // a pack the user turned down isn't missing
                SetupNeeded = Packs.Any(p => p.Recommended && !p.Installed && !p.Declined);
                string? mismatch = root.TryGetProperty("version_mismatch", out var mm)
                    ? mm.GetString() : null;
                if (!keepStatus)
                {
                    StatusLine = mismatch is not null
                        ? mismatch + " Update first, then manage components."
                        : string.Join(" ", notes);
                }
                LoadFailed = false;
            }
            catch (Exception ex)
            {
                GpuText = "Could not load component information.";
                StatusLine = ex.Message;
                StatusIsError = true;
                LoadFailed = true;
            }
            finally
            {
                IsBusy = false;
                Refreshed?.Invoke();
            }
        }

        // Installs every checked-but-missing pack and removes every unchecked-but-installed
        // one, streaming the updater's progress output into the status line.
        public async void Apply()
        {
            var toInstall = Packs.Where(p => p.Selected && !p.Installed).Select(p => p.Name).ToList();
            var toRemove = Packs.Where(p => !p.Selected && p.Installed).Select(p => p.Name).ToList();
            await RunChangesAsync(toInstall, toRemove);
        }

        // What the first-run dialog offers: the engine's preselect set (hardware
        // recommendations, plus RIFE on installs that never managed components), without what the
        // user turned down.
        public List<ComponentItem> MissingPreselected =>
            Packs.Where(p => p.Preselect && !p.Installed && !p.Declined).ToList();

        public async Task InstallMissingPreselectedAsync()
        {
            await RunChangesAsync(MissingPreselected.Select(p => p.Name).ToList(), []);
        }

        private async Task RunChangesAsync(List<string> toInstall, List<string> toRemove)
        {
            if (IsBusy)
            {
                return;
            }
            if (toInstall.Count == 0 && toRemove.Count == 0)
            {
                StatusLine = "Nothing to change.";
                return;
            }

            IsBusy = true;
            StatusIsError = false;
            bool failed = false;
            try
            {
                foreach (var name in toInstall)
                {
                    var (exitCode, output) = await RunUpdaterAsync($"--install {name}",
                        line => StatusLine = $"{TitleOf(name)}: {line}");
                    if (exitCode != 0)
                    {
                        Fail($"Installing {TitleOf(name)} failed. {FailureText(output)}");
                        return;
                    }
                }
                foreach (var name in toRemove)
                {
                    StatusLine = $"Removing {TitleOf(name)}...";
                    var (exitCode, output) = await RunUpdaterAsync($"--remove {name}", null);
                    if (exitCode != 0)
                    {
                        Fail($"Removing {TitleOf(name)} failed. {FailureText(output)}");
                        return;
                    }
                }
                StatusLine = "Done.";
            }
            finally
            {
                IsBusy = false;
                await RefreshAsync(keepStatus: failed);
            }

            void Fail(string text)
            {
                StatusLine = text;
                StatusIsError = true;
                failed = true;
            }
        }

        // The GPU part of a refresh (also set directly by tests).
        public void ApplyGpuReport(Services.TensorRtGpuReport report)
        {
            GpuText = Services.TensorRtGpus.GpuText(report, OperatingSystem.IsWindows());
            GpuNvidia = report.Nvidia;
            TensorRtTooOld = report.TooOld;
            NvidiaGpus = report.Gpus;
            NvidiaComputes = report.Computes;
        }

        public async void Refresh()
        {
            await RefreshAsync();
        }

        private string TitleOf(string name) => Packs.FirstOrDefault(p => p.Name == name)?.Title ?? name;

        // What went wrong, from the updater's output: its error line without the "Updater error:"
        // prefix, plus what it said after it (what to do next), else its last line.
        private static string FailureText(string output)
        {
            var lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            int error = Array.FindLastIndex(lines, l => l.StartsWith("Updater error: ", StringComparison.Ordinal));
            if (error < 0)
            {
                return LastLine(output);
            }
            return string.Join(" ", lines.Skip(error).Select((l, i) => i == 0 ? l["Updater error: ".Length..] : l));
        }

        private static string LastLine(string s) =>
            s.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
             .LastOrDefault() ?? "unknown error";

        // Runs the updater hidden; onLine (marshalled to the UI thread) sees each output
        // line live, the full output is returned for error reporting.
        private static async Task<(int ExitCode, string Output)> RunUpdaterAsync(
            string arguments, Action<string>? onLine)
        {
            var psi = new ProcessStartInfo
            {
                FileName = UpdaterPath,
                Arguments = arguments,
                WorkingDirectory = MainWindowViewModel.RootDir,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            using var process = new Process { StartInfo = psi };
            var output = new System.Text.StringBuilder();
            process.OutputDataReceived += (_, e) =>
            {
                if (e.Data is null)
                {
                    return;
                }
                output.AppendLine(e.Data);
                if (onLine is not null && e.Data.Trim() is { Length: > 0 } line)
                {
                    Dispatcher.UIThread.Post(() => onLine(line));
                }
            };
            process.ErrorDataReceived += (_, e) =>
            {
                if (e.Data is not null)
                {
                    output.AppendLine(e.Data);
                }
            };
            process.Start();
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            await process.WaitForExitAsync();
            return (process.ExitCode, output.ToString());
        }
    }
}
