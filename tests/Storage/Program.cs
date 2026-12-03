// Components > Storage: reading the updater's `--storage --json` (and `aji-runtime location --json`
// when the updater is older), where a move or a chosen folder goes, when the section shows, which
// option is current and which buttons it offers, switching through the updater, and that a store
// whose folder is missing doesn't switch the backend to DirectML (while a copy with nothing installed
// yet isn't taken for one). The updater and aji-runtime are played by this exe (FakeTools.cs). With
// AJI_RUNTIME_EXE (an aji-runtime 0.2.0+ build) it also drives the real tool on a store in a
// temporary folder. Exits nonzero on failure.
using System.Text.Json;
using AnimeJaNaiConfEditor.Services;
using AnimeJaNaiConfEditor.ViewModels;
using ReactiveUI.Builder;

if (FakeTools.Run(args) is int fakeExitCode)
{
    return fakeExitCode;
}

static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }

string dir = Path.Combine(Path.GetTempPath(), $"ajm-storage-{Guid.NewGuid():N}");
string root = Path.Combine(dir, "install");
string data = Path.Combine(root, "animejanai");
string inference = Path.Combine(data, "inference");
string fakeTool = Path.Combine(dir, "not-aji-runtime.exe");
Directory.CreateDirectory(inference);
Directory.CreateDirectory(Path.Combine(data, "onnx"));
File.WriteAllText(Path.Combine(data, "animejanai.conf"), "[global]\nconfig_version=3\nbackend=TensorRT\n");
// before the view model's paths are read
Environment.SetEnvironmentVariable("ANIMEJANAI_DATA_DIR", data);
Environment.SetEnvironmentVariable("ANIMEJANAI_ROOT", root);
string? oldStore = Environment.GetEnvironmentVariable("AJI_RUNTIME_STORE");
int skipped = 0;
try
{
    RxAppBuilder.CreateReactiveUIBuilder().WithCoreServices().BuildApp();

    // location --json
    {
        Check(StoreLocation.Parse("""{"root": "C:\\a", "moved": false, "target": null, "available": true}""") == new StoreLocation.Info(@"C:\a", false, null, true), "a default store");
        var moved = StoreLocation.Parse("""{"root": "C:\\a", "moved": true, "target": "F:\\b", "available": false}""")!;
        Check(moved.Folder == @"F:\b" && moved.Missing && !moved.MovedHere, "a moved store whose folder is missing");
        Check(StoreLocation.Parse("not json") is null && StoreLocation.Parse("[1]") is null, "unreadable output is no answer");
        Console.WriteLine("PASS location --json is read");
    }

    // a move goes into a folder of its own when the picked one has files
    {
        string target = Path.Combine(dir, "target");
        Directory.CreateDirectory(target);
        Check(StoreLocation.MoveTarget(target) == target, "an empty folder");
        Check(StoreLocation.MoveTarget(Path.Combine(target, "new")) == Path.Combine(target, "new"), "a new folder");
        File.WriteAllText(Path.Combine(target, "mine.txt"), "x");
        Check(StoreLocation.MoveTarget(target) == Path.Combine(target, "JaNai shared runtime"), "a folder with files");
        Check(StoreLocation.Size(target) == 1 && StoreLocation.Size(Path.Combine(dir, "nowhere")) == 0, "sizes");
        Console.WriteLine("PASS where a move goes");
    }

    // --storage --json
    {
        var inside = StoreLocation.ParseChoice("""
            {"choice": "inside", "root": "D:\\mpv\\animejanai\\runtime", "moved": false, "target": null, "available": true,
             "inside": "D:\\mpv\\animejanai\\runtime", "shared": "C:\\Users\\me\\AppData\\Local\\the-database\\aji", "installed": true}
            """)!;
        Check(inside is { Choice: StoreLocation.StoreChoice.Inside, Installed: true, Available: true, IsShared: false }, "inside");
        Check(inside.Folder == @"D:\mpv\animejanai\runtime" && inside.Inside == inside.Root && inside.SharedFolder == @"C:\Users\me\AppData\Local\the-database\aji", "inside: its folders");
        Check(inside.Text == "", "inside: nothing to say");
        Check(inside.Bytes is null, "no bytes: an updater from before them");
        Check(StoreLocation.ParseChoice("""{"choice": "shared", "root": "C:\\aji", "installed": true, "bytes": 445644800}""")!.Bytes == 445644800, "bytes: this copy's packs");
        Check(StoreLocation.ParseChoice("""{"choice": "inside", "root": "D:\\in", "installed": false, "bytes": 0}""")!.Bytes == 0, "bytes: none");
        Check(StoreLocation.ParseChoice("""{"choice": "inside", "root": "D:\\in", "bytes": "lots"}""")!.Bytes is null
            && StoreLocation.ParseChoice("""{"choice": "inside", "root": "D:\\in", "bytes": -1}""")!.Bytes is null
            && StoreLocation.ParseChoice("""{"choice": "inside", "root": "D:\\in", "bytes": 1.5}""")!.Bytes is null, "bytes that aren't a size");
        var culture = System.Globalization.CultureInfo.CurrentCulture;
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("de-DE");
        Check(MainWindowViewModel.Gigabytes(445644800) == "0.4 GB" && MainWindowViewModel.Gigabytes(1_550_000_000) == "1.6 GB", "GB, whatever the culture");
        System.Globalization.CultureInfo.CurrentCulture = culture;
        var shared = StoreLocation.ParseChoice("""{"choice": "shared", "root": "C:\\aji", "moved": true, "target": "F:\\aji", "available": true, "inside": "D:\\in", "shared": "C:\\aji", "installed": true}""")!;
        Check(shared is { Choice: StoreLocation.StoreChoice.Shared, IsShared: true, MovedHere: true, Missing: false } && shared.Folder == @"F:\aji" && shared.SharedFolder == @"F:\aji", "shared, moved");
        Check(shared.Text.Contains(@"Moved from C:\aji"), "shared, moved: " + shared.Text);
        // the shared folder was moved, but this copy keeps its runtime inside
        var insideMoved = StoreLocation.ParseChoice("""{"choice": "inside", "root": "D:\\in", "moved": true, "target": "F:\\aji", "available": true, "inside": "D:\\in", "shared": "C:\\aji", "installed": true}""")!;
        Check(insideMoved.Folder == @"D:\in" && !insideMoved.MovedHere && insideMoved.SharedFolder == @"F:\aji", "inside, the shared folder moved");
        var custom = StoreLocation.ParseChoice("""{"choice": "custom", "root": "G:\\JaNai", "available": false, "installed": false}""")!;
        Check(custom is { Choice: StoreLocation.StoreChoice.Custom, Missing: true, Moved: false, Inside: null } && custom.Text.Contains("isn't available"), "custom, unplugged");
        var fresh = StoreLocation.ParseChoice("""{"choice": "shared", "root": "C:\\aji", "available": true, "installed": false}""")!;
        Check(fresh.Text.Contains("isn't installed yet"), "nothing installed yet: " + fresh.Text);
        // anything else is an updater without the choice
        Check(StoreLocation.ParseChoice("""{"root": "C:\\a", "moved": false, "target": null, "available": true}""") is null, "aji-runtime's location is no choice");
        Check(StoreLocation.ParseChoice("""{"choice": "elsewhere", "root": "C:\\a"}""") is null, "an unknown choice");
        Check(StoreLocation.ParseChoice("""{"choice": "inside"}""") is null && StoreLocation.ParseChoice("""{"choice": "inside", "root": ""}""") is null, "no folder");
        Check(StoreLocation.ParseChoice("Usage: AnimeJaNaiUpdater.exe [--check|--apply]") is null && StoreLocation.ParseChoice("") is null
            && StoreLocation.ParseChoice("[1]") is null && StoreLocation.ParseChoice("\"inside\"") is null, "garbage");
        // aji-runtime's answer is the shared store (no choice)
        var old = StoreLocation.Parse("""{"root": "C:\\a", "moved": false, "target": null, "available": true}""")!;
        Check(old is { Choice: null, IsShared: true } && old.SharedFolder == @"C:\a" && old.Text.Contains("default folder"), "an older updater: the shared store");
        Console.WriteLine("PASS --storage --json is read");
    }

    // A folder I choose: a store as it is, a new or empty folder, else a folder of its own inside
    {
        string pick = Path.Combine(dir, "pick");
        Check(StoreLocation.ChoiceTarget(pick) == pick, "a new folder");
        Directory.CreateDirectory(pick);
        Check(StoreLocation.ChoiceTarget(pick) == pick, "an empty folder");
        File.WriteAllText(Path.Combine(pick, "holiday.mkv"), "x");
        string own = Path.Combine(pick, "JaNai shared runtime");
        Check(StoreLocation.ChoiceTarget(pick) == own, "a folder with files");
        Directory.CreateDirectory(own);
        File.WriteAllText(Path.Combine(own, "store.json"), """{"format": 1}""");
        Check(StoreLocation.ChoiceTarget(pick) == own && StoreLocation.IsStore(own), "the folder another app made there");
        Check(StoreLocation.ChoiceTarget(own) == own, "a store picked itself");
        string store = Path.Combine(dir, "other-app-store");
        Directory.CreateDirectory(Path.Combine(store, "packs"));
        File.WriteAllText(Path.Combine(store, "store.json"), """{"format": 1}""");
        Check(StoreLocation.ChoiceTarget(store) == store, "another app's store, with files, is shared as it is");

        var info = new StoreLocation.Info(@"C:\aji", false, null, true) { Choice = StoreLocation.StoreChoice.Custom, Inside = @"D:\mpv\animejanai\runtime", Shared = @"C:\aji" };
        Check(StoreLocation.ChoiceArgument(info, @"D:\mpv\animejanai\runtime") == "inside", "the inside folder is inside");
        Check(!OperatingSystem.IsWindows() || StoreLocation.ChoiceArgument(info, @"d:\MPV\animejanai\runtime\") == "inside", "however it is written");
        Check(StoreLocation.ChoiceArgument(info, @"C:\aji") == "shared", "the shared folder is shared");
        Check(StoreLocation.ChoiceArgument(info, own) == own, "anything else is a folder");
        Check(StoreLocation.SameFolder(@"C:\a\", @"c:\A") == OperatingSystem.IsWindows() && !StoreLocation.SameFolder(@"C:\a", null), "same folder");
        Console.WriteLine("PASS where a chosen folder goes");
    }

    // shown where a store is used and TensorRT is, or can be, installed
    {
        var info = new StoreLocation.Info(@"C:\aji", false, null, true);
        Check(!StoreLocation.Shows(null, true, true), "no store (a dev build, a Manager without the updater)");
        Check(StoreLocation.Shows(info, true, false), "TensorRT installed");
        Check(StoreLocation.Shows(info, false, true) && StoreLocation.Shows(info, false, null), "an NVIDIA GPU (or not known yet), nothing installed");
        Check(!StoreLocation.Shows(info, false, false), "no NVIDIA GPU that can run TensorRT, and no TensorRT");
        Console.WriteLine("PASS when the section shows");
    }

    // shown only where the player uses the store: aji-runtime at the install root and aji-runtime.json
    {
        Check(!StoreLocation.UsedBy(root, data), "no aji-runtime, no aji-runtime.json");
        StoreLocation.AjiRuntimeOverride = fakeTool;
        File.WriteAllText(fakeTool, "");
        Check(!StoreLocation.UsedBy(root, data), "aji-runtime but no aji-runtime.json (no TensorRT in the store, or before the store)");
        File.WriteAllText(Path.Combine(inference, "aji-runtime.json"), "{}");
        Check(StoreLocation.UsedBy(root, data), "both");
        StoreLocation.AjiRuntimeOverride = null;
        Check(!StoreLocation.UsedBy(root, data), "aji-runtime.json without aji-runtime (the AppImage)");
        File.Delete(Path.Combine(inference, "aji-runtime.json"));
        Console.WriteLine("PASS shown where the player uses the store");
    }

    // The view model: built while nothing uses the store, so its startup checks finish at once.
    var vm = new MainWindowViewModel();
    Check(!vm.ShowStorage && vm.Storage is null, "nothing to show");
    // no TensorRT anywhere, but no GPU report either (no updater): nothing is decided, CUDA stays
    Check(vm.CudaState == CudaState.Unknown && vm.ComponentManager.GpuNvidia is null, "no GPU report");
    Check(vm.AnimeJaNaiConf.TensorRtSelected && !vm.AnimeJaNaiConf.BackendAutoFallback && vm.CudaSelectable && vm.BackendNotice == "",
        "no GPU report: the backend stays, notice: " + vm.BackendNotice);
    // from here an RTX 3080 (the updater's report); the player has no built-in CUDA kernels yet
    static TensorRtGpuReport Gpu(string sm) => new(true, "NVIDIA GeForce Test", [("NVIDIA GeForce Test", "5a57ccea-430c-db57-6b2e-a4e89f017fe0")], [])
    {
        Computes = [TensorRtGpus.ParseSm(sm)!.Value],
    };
    vm.ComponentManager.ApplyGpuReport(Gpu("sm86"));

    // The install's TensorRT is in the store (aji-runtime.json names a pack there), which is missing.
    StoreLocation.AjiRuntimeOverride = fakeTool;
    string storeRoot = Path.Combine(dir, "store");
    string trtPack = Path.Combine(storeRoot, "packs", "trt-runtime", "11.4");
    File.WriteAllText(Path.Combine(inference, "aji-runtime.json"),
        "{\"format\": 1, \"trt\": " + System.Text.Json.JsonSerializer.Serialize(trtPack) + "}");
    Check(!MainWindowViewModel.TrtOnDisk(), "TensorRT looks missing");

    // the buttons follow where the store is
    {
        vm.Storage = new StoreLocation.Info(storeRoot, false, null, true);
        Check(vm.ShowStorage && vm.StorageFolderText == storeRoot && !vm.StorageMoved && !vm.StorageMissing, "default: Move...");
        vm.Storage = new StoreLocation.Info(storeRoot, true, @"F:\aji", true);
        Check(vm.StorageFolderText == @"F:\aji" && vm.StorageMoved && !vm.StorageMissing, "moved: Move..., Move Back to Default");
        vm.Storage = new StoreLocation.Info(storeRoot, true, @"F:\aji", false);
        Check(!vm.StorageMoved && vm.StorageMissing && vm.StorageText.Contains("isn't available"), "missing: Try Again, Reset to Default");
        Check(vm.StorageMissingBanner.Contains(@"F:\aji") && !vm.ShowSetupNeeded, "the missing folder, not the setup banner");
        Console.WriteLine("PASS the buttons follow where the store is");
    }

    // A missing store is not "TensorRT isn't installed": the backend stays, and the notice says why.
    {
        vm.RefreshComponentAwareness();
        Check(vm.AnimeJaNaiConf.TensorRtSelected, "a missing store switched the backend");
        Check(vm.BackendNotice.Contains(@"F:\aji isn't available") && vm.BackendNotice.Contains("Components > Storage"), "notice: " + vm.BackendNotice);
        // TensorRT only looks missing, so even with the built-in kernels on an RTX 3080 it isn't
        // NativeOnly: "Use native GPU kernels" (which needs TensorRT) stays available
        string ajiCudaHere = Path.Combine(inference, OperatingSystem.IsWindows() ? "aji_cuda.dll" : "libaji_cuda.so");
        File.WriteAllText(ajiCudaHere, "x");
        vm.RefreshComponentAwareness();
        Check(vm.CudaState == CudaState.Full && vm.NativeKernelsToggleEnabled && vm.CudaSelectable && vm.AnimeJaNaiConf.TensorRtSelected,
            $"a missing store with aji_cuda: {vm.CudaState}, checkbox {(vm.NativeKernelsToggleEnabled ? "on" : "off")}");
        Check(vm.BackendNotice.Contains(@"F:\aji isn't available") && !vm.BackendNotice.Contains(TensorRtGpus.NativeOnlyNotice), "notice: " + vm.BackendNotice);
        File.Delete(ajiCudaHere);
        // once the store is back at the default path but empty (after a reset), TensorRT really is missing
        vm.Storage = new StoreLocation.Info(storeRoot, false, null, true);
        vm.RefreshComponentAwareness();
        Check(!vm.BackendNotice.Contains("isn't available"), "notice after a reset: " + vm.BackendNotice);
        if (OperatingSystem.IsWindows())
        {
            Check(vm.AnimeJaNaiConf.DirectMlSelected && vm.AnimeJaNaiConf.BackendAutoFallback, "TensorRT really missing: DirectML, switching back by itself");
            vm.AnimeJaNaiConf.BackendAutoFallback = false;
            vm.AnimeJaNaiConf.SetTensorRtSelected();
        }
        Console.WriteLine("PASS a missing store keeps the backend");
    }

    // What CUDA can do here decides the backend: the GPU, TensorRT and the built-in CUDA kernels.
    // Windows falls back to DirectML (and back again); Linux has no DirectML and only says why.
    {
        bool windows = OperatingSystem.IsWindows();
        string ajiCuda = Path.Combine(inference, windows ? "aji_cuda.dll" : "libaji_cuda.so");
        string nvinfer = Path.Combine(trtPack, windows ? "nvinfer_11.dll" : "libnvinfer.so.11");
        void Cuda()
        {
            vm.AnimeJaNaiConf.BackendAutoFallback = false;
            vm.AnimeJaNaiConf.SetTensorRtSelected();
            vm.RefreshComponentAwareness();
        }
        void Fallback()
        {
            vm.AnimeJaNaiConf.BackendAutoFallback = true;
            vm.AnimeJaNaiConf.SetDirectMlSelected();
            vm.RefreshComponentAwareness();
        }

        // RTX 30 without TensorRT, the built-in kernels installed: CUDA stays, with the notice
        File.WriteAllText(ajiCuda, "x");
        Cuda();
        Check(vm.CudaState == CudaState.NativeOnly && vm.AnimeJaNaiConf.TensorRtSelected && vm.CudaSelectable, "NativeOnly: CUDA stays");
        Check(vm.BackendNotice == TensorRtGpus.NativeOnlyNotice, "NativeOnly: notice " + vm.BackendNotice);
        Check(!vm.NativeKernelsToggleEnabled, "NativeOnly: native=off can't do anything, so the checkbox is off-limits");
        // a DirectML fallback from before (no TensorRT then) switches back
        Fallback();
        Check(vm.AnimeJaNaiConf.TensorRtSelected && !vm.AnimeJaNaiConf.BackendAutoFallback, "NativeOnly: the DirectML fallback switches back to CUDA");
        if (windows)
            Check(vm.BackendNotice.Contains("switched back to CUDA") && vm.BackendNotice.EndsWith(TensorRtGpus.NativeOnlyNotice), "switched back: " + vm.BackendNotice);
        if (windows)
        {
            // DirectML the user chose stays, and the CUDA notice isn't theirs
            vm.AnimeJaNaiConf.UserSelectDirectMl();
            vm.RefreshComponentAwareness();
            Check(vm.AnimeJaNaiConf.DirectMlSelected && vm.BackendNotice == "", "NativeOnly, DirectML chosen: stays, notice " + vm.BackendNotice);
        }

        // RTX 20 / GTX 16 series without TensorRT: CUDA needs the TensorRT component
        vm.ComponentManager.ApplyGpuReport(Gpu("sm75"));
        Cuda();
        Check(vm.CudaState == CudaState.NeedsTensorRt && vm.NativeKernelsToggleEnabled, "RTX 20 without TensorRT: needs it");
        Check(vm.BackendNotice.Contains("CUDA upscaling on this GPU needs the TensorRT component"), "RTX 20: notice " + vm.BackendNotice);
        if (windows)
            Check(vm.AnimeJaNaiConf.DirectMlSelected && vm.AnimeJaNaiConf.BackendAutoFallback && !vm.CudaSelectable &&
                  vm.BackendNotice.StartsWith("Switched to DirectML: "), "RTX 20 without TensorRT: DirectML, switching back by itself");
        else
            Check(vm.AnimeJaNaiConf.TensorRtSelected && vm.CudaSelectable, "Linux: no DirectML to switch to");

        // TensorRT installed: everything runs, and the fallback switches back
        Directory.CreateDirectory(trtPack);
        File.WriteAllText(nvinfer, "x");
        if (windows)
        {
            vm.RefreshComponentAwareness();
            Check(vm.CudaState == CudaState.Full && vm.AnimeJaNaiConf.TensorRtSelected && !vm.AnimeJaNaiConf.BackendAutoFallback &&
                  vm.BackendNotice == "TensorRT is installed — the backend has switched back to CUDA.", "Full: switched back, notice " + vm.BackendNotice);
        }
        Cuda();
        Check(vm.CudaState == CudaState.Full && vm.CudaSelectable && vm.NativeKernelsToggleEnabled && vm.BackendNotice == "", "Full: notice " + vm.BackendNotice);
        File.Delete(nvinfer);

        // only a GPU too old for CUDA, and no NVIDIA GPU at all
        vm.ComponentManager.ApplyGpuReport(new TensorRtGpuReport(false, "", [], ["NVIDIA GeForce GTX 1080 (compute 6.1)"]));
        Cuda();
        Check(vm.CudaState == CudaState.TooOld && vm.BackendNotice.Contains("GTX 1080 (compute 6.1) is too old"), "too old: notice " + vm.BackendNotice);
        if (windows)
            Check(vm.AnimeJaNaiConf.DirectMlSelected && vm.BackendNotice.StartsWith("Switched to DirectML: CUDA upscaling needs"), "too old: DirectML");
        vm.ComponentManager.ApplyGpuReport(new TensorRtGpuReport(false, "", [], []));
        Cuda();
        Check(vm.CudaState == CudaState.NoNvidia, "no NVIDIA GPU");
        Check(windows ? vm.AnimeJaNaiConf.DirectMlSelected && vm.BackendNotice == "Switched to DirectML: CUDA requires an NVIDIA GPU."
                      : vm.BackendNotice.StartsWith("CUDA upscaling needs an NVIDIA GPU."), "no NVIDIA GPU: notice " + vm.BackendNotice);

        // back to the RTX 3080 without built-in kernels and CUDA, as the tests below expect
        File.Delete(ajiCuda);
        vm.ComponentManager.ApplyGpuReport(Gpu("sm86"));
        Cuda();
        Check(vm.CudaState == CudaState.NeedsTensorRt, "RTX 30, a player without aji_cuda, no TensorRT: needs it");
        vm.AnimeJaNaiConf.BackendAutoFallback = false;
        vm.AnimeJaNaiConf.SetTensorRtSelected();
        Console.WriteLine("PASS what CUDA can do decides the backend, never before the GPU report");
    }

    // From here this exe plays the updater and aji-runtime (FakeTools.cs).
    string fakeDir = Path.Combine(dir, "fake");
    Directory.CreateDirectory(fakeDir);
    Environment.SetEnvironmentVariable("AJM_FAKE_DIR", fakeDir);
    string self = Environment.ProcessPath!;
    string insideDir = Path.Combine(data, "runtime");
    string sharedDir = Path.Combine(dir, "shared");
    string ajiRuntimeJson = Path.Combine(inference, "aji-runtime.json");
    string ajiRuntimeJsonText = File.ReadAllText(ajiRuntimeJson);
    void Fake(string mode) => File.WriteAllText(Path.Combine(fakeDir, "mode.txt"), mode);
    void State(string choice, string storeRoot, bool installed, bool available = true, bool moved = false, string? target = null) =>
        File.WriteAllText(Path.Combine(fakeDir, "storage.json"), JsonSerializer.Serialize(new
        {
            choice, root = storeRoot, moved, target, available, inside = insideDir, shared = sharedDir, installed,
        }));
    string[] Calls() => File.Exists(Path.Combine(fakeDir, "calls.txt")) ? File.ReadAllLines(Path.Combine(fakeDir, "calls.txt")) : [];
    string LastCall() => Calls() is { Length: > 0 } c ? c[^1] : "";
    string Call(params string[] a) => root + "\u001e" + string.Join("\u001f", a);
    File.WriteAllText(Path.Combine(fakeDir, "location.json"),
        JsonSerializer.Serialize(new { root = sharedDir, moved = false, target = (string?)null, available = true }));
    StoreLocation.AjiRuntimeOverride = self;
    StoreLocation.UpdaterOverride = self;

    // what's read: the updater's choice, else (an older updater) aji-runtime's shared store, if TensorRT is in it
    {
        Fake("ok");
        State("inside", insideDir, installed: false);
        var read = await StoreLocation.ReadAsync(root, data);
        Check(read is { Choice: StoreLocation.StoreChoice.Inside, Installed: false } && read.Root == insideDir && read.Shared == sharedDir, "the choice");
        Check(LastCall() == Call("--storage", "--json"), "run in the install root with --storage --json: " + LastCall());

        foreach (var mode in new[] { "old", "garbage" })
        {
            Fake(mode);
            File.Delete(ajiRuntimeJson);
            Check(await StoreLocation.ReadAsync(root, data) is null, mode + ": nothing installed in the shared store, nothing to show (as before)");
            File.WriteAllText(ajiRuntimeJson, ajiRuntimeJsonText);
            Check(await StoreLocation.ReadAsync(root, data) == new StoreLocation.Info(sharedDir, false, null, true), mode + ": the shared store, from aji-runtime");
            Check(LastCall().EndsWith("\u001elocation\u001f--json"), mode + ": aji-runtime location --json: " + LastCall());
        }
        StoreLocation.AjiRuntimeOverride = null;
        Fake("ok");
        Check(await StoreLocation.ReadAsync(root, data) is null, "no aji-runtime at the install root: nothing to show");
        StoreLocation.AjiRuntimeOverride = self;
        Console.WriteLine("PASS what Storage reads");
    }

    // A fresh copy (nothing installed) whose chosen folder's drive isn't there: not "TensorRT only looks missing".
    {
        File.Delete(ajiRuntimeJson);
        State("custom", @"F:\nowhere", installed: false, available: false);
        await vm.RefreshStorage();
        Check(vm.ShowStorage && vm.StorageIsCustom && vm.StorageUnavailable && vm.StorageCustomMissing && !vm.StorageMissing, "fresh, unplugged: shown, not missing TensorRT");
        Check(!vm.BackendNotice.Contains("isn't available"), "fresh: notice " + vm.BackendNotice);
        if (OperatingSystem.IsWindows())
        {
            Check(vm.AnimeJaNaiConf.DirectMlSelected, "fresh: TensorRT really is missing, DirectML");
            vm.AnimeJaNaiConf.BackendAutoFallback = false;
            vm.AnimeJaNaiConf.SetTensorRtSelected();
        }
        // and with nothing in the way, nothing is unavailable
        State("inside", insideDir, installed: false);
        await vm.RefreshStorage();
        Check(vm.ShowStorage && vm.StorageIsInside && !vm.StorageUnavailable && vm.StorageText.Contains("isn't installed yet"), "fresh: inside, nothing installed yet");
        if (OperatingSystem.IsWindows())
        {
            vm.AnimeJaNaiConf.BackendAutoFallback = false;
            vm.AnimeJaNaiConf.SetTensorRtSelected();
        }
        File.WriteAllText(ajiRuntimeJson, ajiRuntimeJsonText);
        Console.WriteLine("PASS a fresh copy isn't a missing folder");
    }

    // Installed in a chosen folder whose drive is unplugged: the backend stays, the notice and banner say why.
    {
        State("custom", @"F:\aji2", installed: true, available: false);
        await vm.RefreshStorage();
        Check(vm.StorageMissing && vm.StorageCustomMissing && !vm.StorageSharedMissing && vm.AnimeJaNaiConf.TensorRtSelected, "custom, unplugged: TensorRT stays");
        Check(vm.BackendNotice.Contains(@"F:\aji2 isn't available"), "notice: " + vm.BackendNotice);
        Check(vm.StorageMissingBanner.Contains(@"F:\aji2") && vm.StorageMissingBanner.Contains("choose another place") && !vm.ShowSetupNeeded, "banner: " + vm.StorageMissingBanner);
        Check(vm.StorageSummary == "Folder not available" && vm.StorageSectionExpanded, "the section opens on it");
        Console.WriteLine("PASS a chosen folder that is missing keeps the backend");
    }

    // which option is current, and the shared folder's buttons only with it
    {
        State("inside", insideDir, installed: true, moved: true, target: @"G:\moved");
        await vm.RefreshStorage();
        Check(vm.HasStorageChoice && vm.StorageIsInside && !vm.StorageIsShared && !vm.StorageIsCustom, "inside is current");
        Check(vm.StorageInsideFolder == insideDir && vm.StorageSharedFolder == @"G:\moved" && vm.StorageFolderText == insideDir, "inside: the folders");
        Check(!vm.AllowSharedStorageChanges && vm.AllowStorageChanges && !vm.StorageMoved && vm.StorageSummary == "Inside this install", "inside: no Move... / Move Back");
        Check(vm.StorageCustomFolder == "No folder chosen", "inside: no folder of my own");

        State("shared", sharedDir, installed: true, moved: true, target: @"G:\moved");
        await vm.RefreshStorage();
        Check(vm.StorageIsShared && vm.AllowSharedStorageChanges && vm.StorageMoved && vm.StorageFolderText == @"G:\moved", "shared, moved: Move..., Move Back to Default");
        State("shared", sharedDir, installed: true, moved: true, target: @"G:\moved", available: false);
        await vm.RefreshStorage();
        Check(vm.StorageSharedMissing && !vm.StorageCustomMissing && vm.StorageMissingBanner.Contains("reset the location"), "shared, missing: Try Again, Reset to Default");

        string mine = Path.Combine(dir, "my runtime ランタイム");
        State("custom", mine, installed: true);
        await vm.RefreshStorage();
        Check(vm.StorageIsCustom && vm.StorageCustomFolder == mine && !vm.AllowSharedStorageChanges && vm.StorageSummary == mine, "custom is current (the folder read back in full)");

        // an updater without the choice: just the shared folder, as before
        Fake("old");
        await vm.RefreshStorage();
        Check(vm.ShowStorage && !vm.HasStorageChoice && vm.NoStorageChoice && vm.StorageIsShared && vm.AllowSharedStorageChanges, "older updater: the shared folder only");
        Fake("ok");
        Console.WriteLine("PASS which option is current");
    }

    // what a switch says it moves: the updater's bytes, else the folder's size
    {
        Directory.CreateDirectory(Path.Combine(insideDir, "packs"));
        File.WriteAllBytes(Path.Combine(insideDir, "packs", "nvinfer.bin"), new byte[1234]);
        State("inside", insideDir, installed: true);
        await vm.RefreshStorage();
        Check(await vm.SwitchBytes() == 1234, "no bytes: the folder's size");
        var withBytes = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(fakeDir, "storage.json")))!.AsObject();
        withBytes["bytes"] = 99;
        File.WriteAllText(Path.Combine(fakeDir, "storage.json"), withBytes.ToJsonString());
        await vm.RefreshStorage();
        Check(await vm.SwitchBytes() == 99 && await vm.StorageBytes() == 1234, "bytes for a switch, the folder for Move...");
        Directory.Delete(insideDir, true);
        Console.WriteLine("PASS what a switch moves");
    }

    // switching through the updater
    {
        State("inside", insideDir, installed: true);
        await vm.RefreshStorage();
        // a folder with a space, other scripts and a trailing separator reaches the updater as one argument
        string mine = Path.Combine(dir, "my runtime ランタイム") + Path.DirectorySeparatorChar;
        var progress = new List<(long, long)>();
        Check(await StoreLocation.SwitchAsync(root, mine, (d, t) => progress.Add((d, t))) is null, "switch");
        Check(LastCall() == Call("--storage", mine), "--storage <folder>: " + LastCall());
        Check(progress.Count == 2 && progress[^1] == (2_000_000, 2_000_000), "progress from AJI_MOVE");

        Check(await vm.SwitchStorage("shared"), "switch to shared");
        // the switch, then storage is read again
        Check(Calls()[^2] == Call("--storage", "shared") && LastCall() == Call("--storage", "--json"), "--storage shared, then --storage --json");
        Check(vm.StorageIsShared && vm.StorageFolderText == sharedDir, $"now shared: {vm.Storage}");
        Check(vm.StorageStatusText == "Done." && vm.AllowStorageChanges && !vm.StorageBusy && !vm.ComponentManager.IsBusy, "done, unblocked");

        Fake("fail");
        Check(!await vm.SwitchStorage("inside"), "a failed switch");
        Check(vm.StorageStatusText == "The player is still running. Close it and try again.", "the updater's reason: " + vm.StorageStatusText);
        Check(vm.StorageIsShared && vm.AllowStorageChanges && !vm.ComponentManager.IsBusy, "still shared, unblocked");
        Fake("ok");

        int calls = Calls().Length;
        vm.ComponentManager.IsBusy = true; // a component install
        Check(!await vm.SwitchStorage("inside") && Calls().Length == calls, "no switch while components change");
        vm.ComponentManager.IsBusy = false;
        vm.StorageBusy = true; // another storage change
        Check(!await vm.SwitchStorage("inside") && Calls().Length == calls, "no switch while another storage change runs");
        vm.StorageBusy = false;
        Check(await vm.SwitchStorage("inside") && vm.StorageIsInside, "then it switches");
        Console.WriteLine("PASS switching through the updater");
    }

    // Components: a failed install says what went wrong and what to do, in the warning color, and
    // the list refresh that follows doesn't wipe it.
    {
        string savedUpdater = ComponentManagerViewModel.UpdaterPath;
        ComponentManagerViewModel.UpdaterPath = self;
        File.WriteAllText(Path.Combine(fakeDir, "components.json"), JsonSerializer.Serialize(new
        {
            package_version = "3.12.3", version_mismatch = (string?)null,
            gpu = new { nvidia = false, sm = "", name = "" }, gpus = Array.Empty<object>(), unsupported_gpus = Array.Empty<object>(),
            packs = new[] { new { name = "rife", bytes = 462444571L, installed = false, recommended = false, preselect = true } },
            notes = Array.Empty<string>(),
        }));
        File.WriteAllText(Path.Combine(fakeDir, "install.txt"), string.Join("\n",
            "Downloading component-rife.7z...",
            "Updater error: Close the player and try again: it is using rife_v4.10.onnx, which this change replaces. You can keep Manager open.",
            "The change didn't finish and addons are paused until it's undone: close the player, then click Apply changes in AnimeJaNai Manager > Components again (or run AnimeJaNaiUpdater --recover)."));
        File.WriteAllText(Path.Combine(fakeDir, "install-exit.txt"), "1");
        var components = new ComponentManagerViewModel();
        await components.RefreshAsync();
        Check(components.Packs.Count == 1 && !components.StatusIsError, "components: listed");
        await components.InstallMissingPreselectedAsync();
        Check(components.StatusIsError && !components.IsBusy, "components: a failure is shown as one");
        Check(components.StatusLine == "Installing RIFE interpolation models failed. Close the player and try again: it is using rife_v4.10.onnx, " +
            "which this change replaces. You can keep Manager open. The change didn't finish and addons are paused until it's undone: close the player, " +
            "then click Apply changes in AnimeJaNai Manager > Components again (or run AnimeJaNaiUpdater --recover).",
            "components: the failure survives the refresh: " + components.StatusLine);
        File.WriteAllText(Path.Combine(fakeDir, "install.txt"), "rife installed.");
        File.WriteAllText(Path.Combine(fakeDir, "install-exit.txt"), "0");
        await components.InstallMissingPreselectedAsync();
        Check(!components.StatusIsError && components.StatusLine == "", "components: success clears it: " + components.StatusLine);
        ComponentManagerViewModel.UpdaterPath = savedUpdater;
        Console.WriteLine("PASS a failed component change stays on screen");
    }

    // Components: TensorRT the user turned down (the updater's `declined`) isn't "setup needed" and
    // isn't offered again; an updater without the key declines nothing. The TensorRT runtime's
    // description and tag follow the GPU: optional on RTX 30 and newer, required on RTX 20 / GTX 16.
    {
        string savedUpdater = ComponentManagerViewModel.UpdaterPath;
        ComponentManagerViewModel.UpdaterPath = self;
        // runtimeOnly: only trt-runtime carries the mark (the builder pack is still preselected);
        // rife: a pack outside the TensorRT group, preselected on a copy that never managed components;
        // offByDefault: the updater's shape for TensorRT off by default (RTX 30 and newer, not installed)
        void Components(string sm, string name, bool? declined, bool runtimeOnly = false, bool rife = false, bool offByDefault = false)
        {
            var packs = new List<Dictionary<string, object>>();
            foreach (var pack in new[] { "trt-runtime", $"trt-{sm}" })
            {
                bool marked = !runtimeOnly || pack == "trt-runtime";
                var p = new Dictionary<string, object> { ["name"] = pack, ["bytes"] = 1_000_000_000L, ["installed"] = false,
                                                         ["recommended"] = !offByDefault, ["optional"] = offByDefault,
                                                         ["preselect"] = !offByDefault && !(marked && declined == true) };
                if (declined is bool d && marked)
                    p["declined"] = d;
                packs.Add(p);
            }
            if (rife)
                packs.Add(new Dictionary<string, object> { ["name"] = "rife", ["bytes"] = 462444571L, ["installed"] = false, ["recommended"] = false, ["preselect"] = true });
            File.WriteAllText(Path.Combine(fakeDir, "components.json"), JsonSerializer.Serialize(new
            {
                package_version = "3.13.0", version_mismatch = (string?)null,
                gpu = new { nvidia = true, sm, name }, gpus = new[] { new { name, uuid = "5a57ccea-430c-db57-6b2e-a4e89f017fe0" } },
                unsupported_gpus = Array.Empty<object>(), packs, notes = Array.Empty<string>(),
            }));
        }
        var components = new ComponentManagerViewModel();

        // RTX 30 and newer: TensorRT is optional and off by default; listed, but not tagged, not setup
        // needed and not offered by setup
        Components("sm86", "NVIDIA GeForce RTX 3080", declined: null, rife: true, offByDefault: true);
        await components.RefreshAsync();
        Check(components.NvidiaComputes.SequenceEqual([(8, 6)]), "the GPU's generation");
        Check(components.Packs.Count == 3 && components.Packs.Where(p => p.Name.StartsWith("trt-")).All(p => p.Optional && !p.Recommended && !p.Preselect),
            "RTX 30: TensorRT is listed as optional");
        Check(components.Packs[0].Description == "Optional on NVIDIA GeForce RTX 3080. Only needed for custom models the built-in CUDA kernels can't run.",
            "RTX 30: " + components.Packs[0].Description);
        Check(components.Packs.All(p => !p.HighlightRecommended && p.StateText == "optional"), "RTX 30: TensorRT is optional, not tagged");
        Check(!components.SetupNeeded && components.MissingPreselected.Select(p => p.Name).SequenceEqual(["rife"]),
            "RTX 30: TensorRT isn't setup needed or offered: " + string.Join(", ", components.MissingPreselected.Select(p => p.Name)));
        // an updater from before `optional` marks those packs recommended: the same here
        Components("sm86", "NVIDIA GeForce RTX 3080", declined: null);
        var older = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(fakeDir, "components.json")))!;
        foreach (var pack in older["packs"]!.AsArray())
            pack!.AsObject().Remove("optional");
        File.WriteAllText(Path.Combine(fakeDir, "components.json"), older.ToJsonString());
        await components.RefreshAsync();
        Check(components.Packs.All(p => p.Optional && !p.Recommended && !p.Preselect && !p.HighlightRecommended) &&
              !components.SetupNeeded && components.MissingPreselected.Count == 0, "RTX 30, older updater: TensorRT is optional");
        // installed TensorRT: a missing builder pack is still recommended
        var installedTrt = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(fakeDir, "components.json")))!;
        installedTrt["packs"]![0]!["installed"] = true;
        File.WriteAllText(Path.Combine(fakeDir, "components.json"), installedTrt.ToJsonString());
        await components.RefreshAsync();
        Check(components.SetupNeeded && components.Packs[1].Recommended && !components.Packs[1].Optional &&
              components.Packs[1].HighlightText == "recommended for this PC", "RTX 30, TensorRT installed: its builder pack is recommended");

        // RTX 20 / GTX 16 series: TensorRT is required, and the declined mark applies
        Components("sm75", "NVIDIA GeForce RTX 2060", declined: null);
        await components.RefreshAsync();
        Check(components.SetupNeeded && components.MissingPreselected.Count == 2 && components.Packs.All(p => !p.Declined), "no declined key: setup needed");

        Components("sm75", "NVIDIA GeForce RTX 2060", declined: false);
        await components.RefreshAsync();
        Check(components.SetupNeeded, "declined: false: setup needed");

        Components("sm75", "NVIDIA GeForce RTX 2060", declined: true);
        await components.RefreshAsync();
        Check(components.Packs.Count == 2 && components.Packs.All(p => p.Declined && p.Recommended), "declined: still listed and recommended");
        Check(!components.SetupNeeded && components.MissingPreselected.Count == 0, "declined: no setup needed, nothing offered");

        // TensorRT is one choice: a declined trt-runtime declines its builder packs too, even
        // unmarked and preselected; packs outside the group are still offered
        Components("sm75", "NVIDIA GeForce RTX 2060", declined: true, runtimeOnly: true, rife: true);
        await components.RefreshAsync();
        Check(components.Packs.Where(p => p.Name.StartsWith("trt-")).All(p => p.Declined) && !components.Packs.Single(p => p.Name == "rife").Declined,
            "only trt-runtime marked: the TensorRT group is declined, RIFE isn't");
        Check(!components.SetupNeeded, "only trt-runtime marked: no setup needed");
        Check(components.MissingPreselected.Select(p => p.Name).SequenceEqual(["rife"]), "only trt-runtime marked: only RIFE offered: " +
            string.Join(", ", components.MissingPreselected.Select(p => p.Name)));
        // a declined builder pack alone doesn't decline the runtime
        Components("sm75", "NVIDIA GeForce RTX 2060", declined: null);
        var json = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(fakeDir, "components.json")))!;
        json["packs"]![1]!["declined"] = true;
        File.WriteAllText(Path.Combine(fakeDir, "components.json"), json.ToJsonString());
        await components.RefreshAsync();
        Check(components.SetupNeeded && !components.Packs[0].Declined && components.Packs[1].Declined, "only the builder pack declined: the runtime is still setup needed");

        Components("sm75", "NVIDIA GeForce RTX 2060", declined: null);
        await components.RefreshAsync();
        Check(components.Packs[0].Description.StartsWith("Required for NVIDIA upscaling on NVIDIA GeForce RTX 2060 (RTX 20 / GTX 16 series); without it "),
            "RTX 20: " + components.Packs[0].Description);
        Check(components.Packs.All(p => p.HighlightRecommended && p.HighlightText == "required for this PC"), "RTX 20: TensorRT is tagged required");
        ComponentManagerViewModel.UpdaterPath = savedUpdater;
        Console.WriteLine("PASS declined TensorRT isn't setup needed; the description follows the GPU");
    }

    // back to the state the integration test below expects: no updater, aji-runtime.json in place
    StoreLocation.UpdaterOverride = null;
    StoreLocation.AjiRuntimeOverride = fakeTool;
    Environment.SetEnvironmentVariable("AJM_FAKE_DIR", null);
    File.WriteAllText(ajiRuntimeJson, ajiRuntimeJsonText);
    vm.AnimeJaNaiConf.BackendAutoFallback = false;
    vm.AnimeJaNaiConf.SetTensorRtSelected();

    // Against a real aji-runtime, on a store in a temporary folder: what the Storage buttons run.
    string? exe = Environment.GetEnvironmentVariable("AJI_RUNTIME_EXE");
    if (!File.Exists(exe))
    {
        Console.WriteLine("SKIP aji-runtime integration: set AJI_RUNTIME_EXE to an aji-runtime 0.2.0+ build");
        skipped++;
    }
    else
    {
        Directory.CreateDirectory(Path.Combine(storeRoot, "packs", "trt-runtime", "11.4"));
        File.WriteAllText(Path.Combine(storeRoot, "store.json"), """{"format": 1}""");
        string nvinfer = OperatingSystem.IsWindows() ? "nvinfer_11.dll" : "libnvinfer.so.11";
        File.WriteAllBytes(Path.Combine(trtPack, nvinfer), new byte[1_000_000]);
        Environment.SetEnvironmentVariable("AJI_RUNTIME_STORE", storeRoot);
        StoreLocation.AjiRuntimeOverride = exe;

        Check(await StoreLocation.GetAsync(root) == new StoreLocation.Info(storeRoot, false, null, true), "a default store");
        await vm.RefreshStorage();
        Check(vm.ShowStorage && !vm.StorageMoved && !vm.StorageMissing && MainWindowViewModel.TrtOnDisk(), "the section, read through aji-runtime");

        string dest = Path.Combine(dir, "other-drive");
        var progress = new List<(long, long)>();
        Check(await StoreLocation.ChangeAsync(root, ["move", dest], (d, t) => progress.Add((d, t))) is null, "move");
        Check(progress.Count > 0 && progress[^1].Item1 == progress[^1].Item2 && progress[^1].Item2 >= 1_000_000, "progress reaches the store's size");
        var moved = await StoreLocation.GetAsync(root);
        Check(moved is { Moved: true, Available: true } && Path.GetFullPath(moved.Folder) == Path.GetFullPath(dest), "moved");
        Check(MainWindowViewModel.TrtOnDisk(), "TensorRT is read through the default path");

        Check((await StoreLocation.ChangeAsync(root, ["reset"], null))?.Contains("move it back instead") == true, "reset is refused while the folder is there");

        Directory.Move(dest, dest + "-unplugged");
        await vm.RefreshStorage();
        Check(vm.StorageMissing && !MainWindowViewModel.TrtOnDisk(), "unplugged");
        Check(vm.AnimeJaNaiConf.TensorRtSelected && vm.BackendNotice.Contains("isn't available"), "unplugged: the backend stays, notice: " + vm.BackendNotice);
        Check((await StoreLocation.ChangeAsync(root, ["move", "--default"], null))?.Contains("missing") == true, "move back is refused while missing");
        Check(await StoreLocation.ChangeAsync(root, ["reset"], null) is null, "reset");
        Check(await StoreLocation.GetAsync(root) == new StoreLocation.Info(storeRoot, false, null, true), "a default store again");
        Check(Directory.Exists(dest + "-unplugged"), "reset never touches the folder");

        Directory.Move(dest + "-unplugged", dest);
        Check(await StoreLocation.ChangeAsync(root, ["move", Path.Combine(dir, "d2")], null) is null, "move to a new folder");
        Check(await StoreLocation.ChangeAsync(root, ["move", "--default"], null) is null, "move back");
        Check(await StoreLocation.GetAsync(root) is { Moved: false }, "back at the default path");
        Console.WriteLine("PASS move, unplug, reset and move back through aji-runtime");
    }

    Console.WriteLine(skipped == 0 ? "storage tests passed" : $"storage tests passed ({skipped} skipped)");
    return 0;
}
catch (Exception ex)
{
    Console.Error.WriteLine(ex);
    return 1;
}
finally
{
    StoreLocation.AjiRuntimeOverride = null;
    StoreLocation.UpdaterOverride = null;
    Environment.SetEnvironmentVariable("AJM_FAKE_DIR", null);
    Environment.SetEnvironmentVariable("AJI_RUNTIME_STORE", oldStore);
    // a failed step can leave the store's default path a link (maybe a dangling one): remove the link
    // itself first, so cleaning up never follows it
    try
    {
        var link = new DirectoryInfo(Path.Combine(dir, "store"));
        if (link.LinkTarget is not null)
        {
            link.Delete();
        }
        Directory.Delete(dir, true);
    }
    catch (IOException) { }
    catch (UnauthorizedAccessException) { }
}
