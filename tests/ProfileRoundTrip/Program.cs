using AnimeJaNaiConfEditor.ViewModels;
using ReactiveUI.Builder;

try
{
    RxAppBuilder.CreateReactiveUIBuilder().WithCoreServices().BuildApp();
    string data = Path.Combine(AppContext.BaseDirectory, "fixtures", Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(Path.Combine(data, "onnx"));
    Environment.SetEnvironmentVariable("ANIMEJANAI_DATA_DIR", data);
    File.WriteAllText(Path.Combine(data, "animejanai.conf"),
        "[global]\nconfig_version=2\nbackend=DirectML\ndefault_slot=0\n" +
        "[slot_1]\nprofile_name=Round trip\nchain_1_rife=yes\nchain_1_rife_ensemble=yes\n");
    var vm = new MainWindowViewModel();
    vm.SelectedSlotNumber = "1";
    if (vm.AnimeJaNaiConf.AutoDisplayRefresh)
        throw new Exception("Automatic display refresh must default to off");
    foreach (bool enabled in new[] { true, false })
    {
        vm.AnimeJaNaiConf.AutoDisplayRefresh = enabled;
        string full = Path.Combine(data, $"display-refresh-{enabled}.conf");
        vm.WriteAnimeJaNaiConf(full);
        if (vm.ReadAnimeJaNaiConf(full).AutoDisplayRefresh != enabled)
            throw new Exception($"Full config lost automatic display refresh={enabled}");
        if (vm.ReadAnimeJaNaiConf(Path.Combine(data, "animejanai.conf")).AutoDisplayRefresh != enabled)
            throw new Exception($"Autosave lost automatic display refresh={enabled}");
        Console.WriteLine($"PASS automatic display refresh={enabled} export/reload and autosave");
    }
    // The backend: each choice writes [global] backend= and reads back as itself (Vulkan: libaji's
    // aji_vk, which the dispatcher selects for "Vulkan" in any case). The NVIDIA one is CUDA.
    {
        string Text(string conf) => File.ReadAllText(conf).Replace("\r", "");
        foreach (var (set, name) in new (Action, string)[] {
                     (vm.AnimeJaNaiConf.UserSelectVulkan, "Vulkan"), (vm.AnimeJaNaiConf.UserSelectTensorRt, "CUDA"),
                     (vm.AnimeJaNaiConf.UserSelectDirectMl, "DirectML") })
        {
            set();
            string full = Path.Combine(data, $"backend-{name}.conf");
            vm.WriteAnimeJaNaiConf(full);
            if (!Text(full).Contains($"backend={name}\n"))
                throw new Exception($"Full config lacks backend={name}:\n{Text(full)}");
            var back = vm.ReadAnimeJaNaiConf(full);
            if (back.SelectedBackend.ToString() != name || (back.VulkanSelected ? 1 : 0) + (back.DirectMlSelected ? 1 : 0) + (back.TensorRtSelected ? 1 : 0) != 1)
                throw new Exception($"backend={name} read back as {back.SelectedBackend}");
            if (vm.ReadAnimeJaNaiConf(Path.Combine(data, "animejanai.conf")).SelectedBackend.ToString() != name)
                throw new Exception($"Autosave lost backend={name}");
            Console.WriteLine($"PASS backend={name} export/reload and autosave");
        }
        // Hand-written and older values read in any case: the older TensorRT names are CUDA, NCNN is
        // DirectML, vk is Vulkan, and absent or unknown is CUDA (as libaji treats them). Each is
        // written back under its current name: a legacy backend=TensorRT as CUDA, a lower-case
        // directml (which read as TensorRT before) as DirectML. TensorRT-RTX (and its other
        // spellings) shows as CUDA but is written back as TensorRT-RTX: its engine fallback.
        foreach (var (value, button, written) in new[] {
                     ("CUDA", "CUDA", "CUDA"), ("cuda", "CUDA", "CUDA"), ("Cuda", "CUDA", "CUDA"),
                     ("cuda-native", "CUDA", "CUDA"), ("CUDA-Native", "CUDA", "CUDA"),
                     ("TensorRT", "CUDA", "CUDA"), ("tensorrt", "CUDA", "CUDA"), ("TENSORRT", "CUDA", "CUDA"),
                     ("TensorRT-RTX", "CUDA", "TensorRT-RTX"), ("tensorrt-rtx", "CUDA", "TensorRT-RTX"), ("TENSORRT-RTX", "CUDA", "TensorRT-RTX"),
                     ("TensorRT_RTX", "CUDA", "TensorRT-RTX"), ("tensorrt_rtx", "CUDA", "TensorRT-RTX"),
                     ("TRT-RTX", "CUDA", "TensorRT-RTX"), ("trt-rtx", "CUDA", "TensorRT-RTX"),
                     ("TRTRTX", "CUDA", "TensorRT-RTX"), ("trtrtx", "CUDA", "TensorRT-RTX"), (" TrtRtx ", "CUDA", "TensorRT-RTX"),
                     ("DirectML", "DirectML", "DirectML"), ("directml", "DirectML", "DirectML"), ("DIRECTML", "DirectML", "DirectML"),
                     ("NCNN", "DirectML", "DirectML"), ("ncnn", "DirectML", "DirectML"),
                     ("Vulkan", "Vulkan", "Vulkan"), ("vulkan", "Vulkan", "Vulkan"), ("vk", "Vulkan", "Vulkan"), (" VK ", "Vulkan", "Vulkan"),
                     ("", "CUDA", "CUDA"), ("something-new", "CUDA", "CUDA") })
        {
            string handConf = Path.Combine(data, "backend-hand.conf");
            File.WriteAllText(handConf, $"[global]\nconfig_version=3\nbackend={value}\n");
            var read = vm.ReadAnimeJaNaiConf(handConf);
            if (read.SelectedBackend.ToString() != button ||
                (read.VulkanSelected ? 1 : 0) + (read.DirectMlSelected ? 1 : 0) + (read.TensorRtSelected ? 1 : 0) != 1)
                throw new Exception($"backend={value} must read as {button}, not {read.SelectedBackend}");
            string back = MainWindowViewModel.ParsedAnimeJaNaiConf(read)!.GetValue("global", "backend");
            if (back != written)
                throw new Exception($"backend={value} must be written back as backend={written}, not {back}");
            // and the saved file reads back the same
            string saved = Path.Combine(data, "backend-hand-saved.conf");
            MainWindowViewModel.ParsedAnimeJaNaiConf(read)!.Save(saved);
            var again = vm.ReadAnimeJaNaiConf(saved);
            if (again.SelectedBackend.ToString() != button || again.EngineFallbackRtx != (written == "TensorRT-RTX") ||
                MainWindowViewModel.ParsedAnimeJaNaiConf(again)!.GetValue("global", "backend") != written)
                throw new Exception($"backend={value} must survive a second load/save as backend={written}");
        }
        // TensorRT-RTX through the UI: the CUDA button again keeps it (a click on the selected toggle
        // unchecks it before its command runs), the automatic DirectML fallback and back keeps it,
        // choosing DirectML or Vulkan and then CUDA is plain CUDA.
        {
            string BackendOf(AnimeJaNaiConf c) => MainWindowViewModel.ParsedAnimeJaNaiConf(c)!.GetValue("global", "backend");
            string rtxConf = Path.Combine(data, "backend-rtx.conf");
            File.WriteAllText(rtxConf, "[global]\nconfig_version=3\nbackend=TensorRT-RTX\n");
            var rtx = vm.ReadAnimeJaNaiConf(rtxConf);
            rtx.TensorRtSelected = false; // the toggle unchecking itself
            rtx.UserSelectTensorRt();
            if (!rtx.TensorRtSelected || BackendOf(rtx) != "TensorRT-RTX")
                throw new Exception($"The CUDA button on CUDA must keep TensorRT-RTX, not {BackendOf(rtx)}");
            rtx.UserSelectTensorRt();
            if (BackendOf(rtx) != "TensorRT-RTX")
                throw new Exception("Selecting CUDA again must keep TensorRT-RTX");
            // the automatic fallback, saved and read back (a restart) before it switches back:
            // backend_auto_fallback_from keeps TensorRT-RTX meanwhile
            string Global(string file, string key) => new Salaros.Configuration.ConfigParser(file).GetValue("global", key, "");
            string fallbackConf = Path.Combine(data, "backend-rtx-fallback.conf");
            rtx.BackendAutoFallback = true;
            rtx.SetDirectMlSelected();
            MainWindowViewModel.ParsedAnimeJaNaiConf(rtx)!.Save(fallbackConf);
            if (Global(fallbackConf, "backend") != "DirectML" || Global(fallbackConf, "backend_auto_fallback") != "yes" ||
                Global(fallbackConf, "backend_auto_fallback_from") != "TensorRT-RTX")
                throw new Exception($"The automatic fallback from TensorRT-RTX must say so:\n{Text(fallbackConf)}");
            rtx = vm.ReadAnimeJaNaiConf(fallbackConf);
            if (!rtx.DirectMlSelected || !rtx.BackendAutoFallback || !rtx.EngineFallbackRtx)
                throw new Exception("The automatic fallback from TensorRT-RTX must read back as one");
            MainWindowViewModel.ParsedAnimeJaNaiConf(rtx)!.Save(fallbackConf); // a save while it stands
            rtx = vm.ReadAnimeJaNaiConf(fallbackConf);
            rtx.BackendAutoFallback = false; // what RefreshComponentAwareness does to switch back
            rtx.SetTensorRtSelected();
            MainWindowViewModel.ParsedAnimeJaNaiConf(rtx)!.Save(fallbackConf);
            if (Global(fallbackConf, "backend") != "TensorRT-RTX" || Global(fallbackConf, "backend_auto_fallback") != "no" ||
                Text(fallbackConf).Contains("backend_auto_fallback_from"))
                throw new Exception($"Switching back after a restart must write TensorRT-RTX:\n{Text(fallbackConf)}");
            if (vm.ReadAnimeJaNaiConf(fallbackConf) is not { TensorRtSelected: true, EngineFallbackRtx: true })
                throw new Exception("TensorRT-RTX after the fallback must read back");
            // a plain CUDA fallback writes no backend_auto_fallback_from, and the key counts only with
            // the fallback on (any spelling of TensorRT-RTX)
            string plainConf = Path.Combine(data, "backend-cuda.conf");
            File.WriteAllText(plainConf, "[global]\nconfig_version=3\nbackend=CUDA\n");
            var plain = vm.ReadAnimeJaNaiConf(plainConf);
            plain.BackendAutoFallback = true;
            plain.SetDirectMlSelected();
            MainWindowViewModel.ParsedAnimeJaNaiConf(plain)!.Save(fallbackConf);
            if (Text(fallbackConf).Contains("backend_auto_fallback_from") || vm.ReadAnimeJaNaiConf(fallbackConf).EngineFallbackRtx)
                throw new Exception($"A plain CUDA fallback has no backend_auto_fallback_from:\n{Text(fallbackConf)}");
            foreach (var (fallback, from, expected) in new[] { ("yes", "trt-rtx", true), ("yes", "TRTRTX", true), ("yes", "CUDA", false),
                                                               ("no", "TensorRT-RTX", false) })
            {
                File.WriteAllText(fallbackConf, $"[global]\nconfig_version=3\nbackend=DirectML\nbackend_auto_fallback={fallback}\nbackend_auto_fallback_from={from}\n");
                var fromKey = vm.ReadAnimeJaNaiConf(fallbackConf);
                if (fromKey.EngineFallbackRtx != expected)
                    throw new Exception($"backend_auto_fallback={fallback} backend_auto_fallback_from={from} must read as {(expected ? "" : "not ")}TensorRT-RTX");
                fromKey.BackendAutoFallback = false;
                fromKey.SetTensorRtSelected();
                if (BackendOf(fromKey) != (expected ? "TensorRT-RTX" : "CUDA"))
                    throw new Exception($"backend_auto_fallback_from={from}: switched back as {BackendOf(fromKey)}");
            }
            // the user choosing DirectML ends the fallback and its TensorRT-RTX
            rtx = vm.ReadAnimeJaNaiConf(rtxConf);
            rtx.BackendAutoFallback = true;
            rtx.SetDirectMlSelected();
            rtx.UserSelectDirectMl();
            MainWindowViewModel.ParsedAnimeJaNaiConf(rtx)!.Save(fallbackConf);
            if (Text(fallbackConf).Contains("backend_auto_fallback_from") || Global(fallbackConf, "backend_auto_fallback") != "no")
                throw new Exception($"DirectML chosen by the user ends the fallback:\n{Text(fallbackConf)}");
            foreach (Action<AnimeJaNaiConf> other in new Action<AnimeJaNaiConf>[] { c => c.UserSelectDirectMl(), c => c.UserSelectVulkan() })
            {
                rtx = vm.ReadAnimeJaNaiConf(rtxConf);
                other(rtx);
                rtx.UserSelectTensorRt();
                if (BackendOf(rtx) != "CUDA" || rtx.EngineFallbackRtx)
                    throw new Exception($"DirectML or Vulkan, then CUDA, is plain CUDA, not {BackendOf(rtx)}");
            }
            // the autosaved conf
            vm.AnimeJaNaiConf.UserSelectTensorRt();
            vm.AnimeJaNaiConf.EngineFallbackRtx = true;
            string main = Path.Combine(data, "animejanai.conf");
            if (!Text(main).Contains("backend=TensorRT-RTX\n"))
                throw new Exception($"Autosave lost backend=TensorRT-RTX:\n{Text(main)}");
            vm.AnimeJaNaiConf.UserSelectTensorRt();
            if (!Text(main).Contains("backend=TensorRT-RTX\n") || vm.ReadAnimeJaNaiConf(main) is not { TensorRtSelected: true, EngineFallbackRtx: true })
                throw new Exception("The CUDA button must keep the autosaved TensorRT-RTX");
            vm.AnimeJaNaiConf.UserSelectDirectMl();
            if (!Text(main).Contains("backend=DirectML\n") || vm.AnimeJaNaiConf.EngineFallbackRtx)
                throw new Exception($"Autosave lost backend=DirectML:\n{Text(main)}");
            Console.WriteLine("PASS backend=TensorRT-RTX survives load/save and the CUDA button, and DirectML/Vulkan then CUDA resets it");
        }
        string absent = Path.Combine(data, "backend-absent.conf");
        File.WriteAllText(absent, "[global]\nconfig_version=3\n");
        if (vm.ReadAnimeJaNaiConf(absent).SelectedBackend != Backend.CUDA)
            throw new Exception("An absent backend must read as CUDA");
        Console.WriteLine("PASS hand-written and older backend values read in any case and are written back as CUDA / TensorRT-RTX / DirectML / Vulkan");
    }
    // Held-frame reuse: [global] reuse_held_frames, on when absent (the fixture has no key).
    {
        if (!vm.AnimeJaNaiConf.ReuseHeldFrames)
            throw new Exception("Reusing held frames must default to on when the key is absent");
        string Text(string conf) => File.ReadAllText(conf).Replace("\r", "");
        foreach (bool reuse in new[] { false, true })
        {
            vm.AnimeJaNaiConf.ReuseHeldFrames = reuse;
            string full = Path.Combine(data, $"reuse-held-{reuse}.conf");
            vm.WriteAnimeJaNaiConf(full);
            if (!Text(full).Contains($"reuse_held_frames={(reuse ? "yes" : "no")}\n"))
                throw new Exception($"Full config lacks reuse_held_frames={reuse}:\n{Text(full)}");
            if (vm.ReadAnimeJaNaiConf(full).ReuseHeldFrames != reuse)
                throw new Exception($"Full config lost reuse held frames={reuse}");
            if (vm.ReadAnimeJaNaiConf(Path.Combine(data, "animejanai.conf")).ReuseHeldFrames != reuse)
                throw new Exception($"Autosave lost reuse held frames={reuse}");
            Console.WriteLine($"PASS reuse held frames={reuse} export/reload and autosave");
        }
        // Hand-edited values read as libaji reads them: only no/off/false/0 turn it off.
        foreach (var (value, expected) in new[] { ("no", false), ("off", false), (" FALSE ", false), ("0", false),
                                                   ("yes", true), ("on", true), ("auto", true), ("", true) })
        {
            string handConf = Path.Combine(data, "reuse-held-hand.conf");
            File.WriteAllText(handConf, $"[global]\nconfig_version=3\nreuse_held_frames={value}\n");
            if (vm.ReadAnimeJaNaiConf(handConf).ReuseHeldFrames != expected)
                throw new Exception($"reuse_held_frames={value} must read as {(expected ? "on" : "off")}");
        }
        Console.WriteLine("PASS hand-written reuse_held_frames values read like libaji");
    }

    // Native kernels: [global] native, on when absent (the fixture has no key).
    {
        if (!vm.AnimeJaNaiConf.UseNativeKernels)
            throw new Exception("Native kernels must default to on when the key is absent");
        string Text(string conf) => File.ReadAllText(conf).Replace("\r", "");
        foreach (bool native in new[] { false, true })
        {
            vm.AnimeJaNaiConf.UseNativeKernels = native;
            string full = Path.Combine(data, $"native-{native}.conf");
            vm.WriteAnimeJaNaiConf(full);
            if (!Text(full).Contains($"native={(native ? "on" : "off")}\n"))
                throw new Exception($"Full config lacks native={native}:\n{Text(full)}");
            if (vm.ReadAnimeJaNaiConf(full).UseNativeKernels != native)
                throw new Exception($"Full config lost native={native}");
            if (vm.ReadAnimeJaNaiConf(Path.Combine(data, "animejanai.conf")).UseNativeKernels != native)
                throw new Exception($"Autosave lost native={native}");
            Console.WriteLine($"PASS native={native} export/reload and autosave");
        }
        // Hand-edited values read as libaji reads them: only off/no turn it off.
        foreach (var (value, expected) in new[] { ("off", false), (" NO ", false), ("on", true), ("yes", true),
                                                   ("auto", true), ("", true) })
        {
            string handConf = Path.Combine(data, "native-hand.conf");
            File.WriteAllText(handConf, $"[global]\nconfig_version=3\nnative={value}\n");
            if (vm.ReadAnimeJaNaiConf(handConf).UseNativeKernels != expected)
                throw new Exception($"native={value} must read as {(expected ? "on" : "off")}");
        }
        Console.WriteLine("PASS hand-written native values read like libaji");
    }

    // GPU choice: gpu_tensorrt / gpu_directml, written only when a GPU is chosen.
    {
        string Text(string conf) => File.ReadAllText(conf).Replace("\r", "");
        string auto = Path.Combine(data, "gpu-auto.conf");
        vm.WriteAnimeJaNaiConf(auto);
        if (Text(auto).Contains("gpu_"))
            throw new Exception("Auto must not write gpu_ keys");
        vm.AnimeJaNaiConf.GpuTensorRt = "5a57ccea-430c-db57-6b2e-a4e89f017fe0";
        vm.AnimeJaNaiConf.GpuDirectMl = "Intel(R) UHD Graphics 770";
        string chosen = Path.Combine(data, "gpu-chosen.conf");
        vm.WriteAnimeJaNaiConf(chosen);
        var reread = vm.ReadAnimeJaNaiConf(chosen);
        if (reread.GpuTensorRt != "5a57ccea-430c-db57-6b2e-a4e89f017fe0" || reread.GpuDirectMl != "Intel(R) UHD Graphics 770" ||
            !Text(chosen).Contains("gpu_directml=Intel(R) UHD Graphics 770\n"))
            throw new Exception($"Full config lost the GPU choice:\n{Text(chosen)}");
        vm.AnimeJaNaiConf.GpuTensorRt = "";
        vm.AnimeJaNaiConf.GpuDirectMl = "";
        string autoAgain = Path.Combine(data, "gpu-auto-again.conf");
        vm.WriteAnimeJaNaiConf(autoAgain);
        if (Text(autoAgain) != Text(auto))
            throw new Exception("Going back to Auto must restore the original config");
        Console.WriteLine("PASS GPU choice round-trips, Auto writes nothing");
    }

    // Experimental detection is opt-in and must survive save/import/autosave.
    string baseline = Path.Combine(data, "rife-default.conf");
    vm.WriteAnimeJaNaiConf(baseline);
    if (vm.CurrentSlot.Chains[0].RifeEnhancedSceneDetection ||
        File.ReadAllText(baseline).Contains("rife_scene_detect_enhanced"))
        throw new Exception("Existing profiles must leave experimental detection off");
    foreach (bool enhanced in new[] { true, false })
    {
        vm.CurrentSlot.Chains[0].RifeEnhancedSceneDetection = enhanced;
        if (vm.ReadAnimeJaNaiConf(Path.Combine(data, "animejanai.conf"))
            .UpscaleSlots.First(s => s.SlotNumber == "1").Chains[0].RifeEnhancedSceneDetection != enhanced)
            throw new Exception($"Autosave lost enhanced detection={enhanced}");
        string full = Path.Combine(data, $"rife-full-{enhanced}.conf");
        vm.WriteAnimeJaNaiConf(full);
        if (vm.ReadAnimeJaNaiConf(full).UpscaleSlots.First(s => s.SlotNumber == "1")
            .Chains[0].RifeEnhancedSceneDetection != enhanced ||
            File.ReadAllText(full).Contains("rife_scene_detect_enhanced=yes") != enhanced)
            throw new Exception($"Full config lost enhanced detection={enhanced}");
        string profile = Path.Combine(data, $"rife-profile-{enhanced}.conf");
        vm.WriteAnimeJaNaiCurrentProfileConf(profile);
        vm.CurrentSlot.Chains[0].RifeEnhancedSceneDetection = !enhanced;
        vm.ReadAnimeJaNaiConfToCurrentSlot(profile, false);
        if (vm.CurrentSlot.Chains[0].RifeEnhancedSceneDetection != enhanced)
            throw new Exception($"Profile import lost enhanced detection={enhanced}");
        if (!enhanced && File.ReadAllText(full) != File.ReadAllText(baseline))
            throw new Exception("Disabling enhanced detection must restore the original config");
        Console.WriteLine($"PASS enhanced detection={enhanced} export/import and autosave");
    }

    foreach (bool ensemble in new[] { true, false })
    {
        vm.CurrentSlot.Chains[0].RifeEnsemble = ensemble;
        string profile = Path.Combine(data, $"ensemble-{ensemble}.conf");
        vm.WriteAnimeJaNaiCurrentProfileConf(profile);
        // Change the destination first so a skipped assignment cannot pass.
        vm.CurrentSlot.Chains[0].RifeEnsemble = !ensemble;
        vm.ReadAnimeJaNaiConfToCurrentSlot(profile, false);
        if (vm.CurrentSlot.Chains[0].RifeEnsemble != ensemble)
            throw new Exception($"Profile import lost RIFE ensemble={ensemble}");
        Console.WriteLine($"PASS ensemble={ensemble}");
    }


    // Temporal fix: chain_N_temporal_fix_model / _scene_threshold, the models untouched.
    foreach (var name in new[] { "temporalfix_s1_v1_op18_fp16", "temporalfix_s1_v1.1_op18_fp16",
                                 "temporalfix_s2_v1_op18_fp16", "temporalfix_s3_v1_op18_fp16", "upscaler" })
        File.WriteAllBytes(Path.Combine(data, "onnx", name + ".onnx"), []);
    if (MainWindowViewModel.TemporalFixModelName(1) != "temporalfix_s1_v1.1_op18_fp16")
        throw new Exception("Temporal fix must pick the newest model version, not the last in ordinal order");
    var chain = vm.CurrentSlot.Chains[0];
    chain.AddModel();
    chain.Models[0].Name = "upscaler";
    string Section(string conf) => File.ReadAllText(conf).Replace("\r", "");
    string off = Path.Combine(data, "tfix-off.conf");
    vm.WriteAnimeJaNaiConf(off);
    if (Section(off).Contains("temporal_fix") || Section(off).Contains("chain_1_upscale") || Section(off).Contains("model_2_"))
        throw new Exception("Features that are off must not write keys");
    foreach (int strength in new[] { 1, 2, 3 })
    {
        chain.EnableTemporalFix = true;
        chain.TemporalFixStrength = strength;
        chain.TemporalFixSceneThreshold = 0.2M;
        string full = Path.Combine(data, $"tfix-{strength}.conf");
        vm.WriteAnimeJaNaiConf(full);
        string text = Section(full);
        if (!text.Contains($"chain_1_temporal_fix_model={MainWindowViewModel.TemporalFixModelName(strength)}\n") ||
            !text.Contains("chain_1_temporal_fix_scene_threshold=0.2\n") || text.Contains("model_2_") ||
            !text.Contains("chain_1_model_1_name=upscaler\n"))
            throw new Exception($"Full config lacks the temporal fix keys for strength {strength}:\n{text}");
        var reread = vm.ReadAnimeJaNaiConf(full).UpscaleSlots.First(s => s.SlotNumber == "1").Chains[0];
        if (!reread.EnableTemporalFix || reread.TemporalFixStrength != strength || reread.TemporalFixSceneThreshold != 0.2M ||
            reread.Models.Count != 1 || reread.Models[0].Name != "upscaler")
            throw new Exception($"Full config lost temporal fix strength {strength}");

        string profile = Path.Combine(data, $"tfix-profile-{strength}.conf");
        vm.WriteAnimeJaNaiCurrentProfileConf(profile);
        chain.EnableTemporalFix = false;
        vm.ReadAnimeJaNaiConfToCurrentSlot(profile, false);
        chain = vm.CurrentSlot.Chains[0];
        if (!chain.EnableTemporalFix || chain.TemporalFixStrength != strength || chain.Models.Count != 1)
            throw new Exception($"Profile import lost temporal fix strength {strength}");
        Console.WriteLine($"PASS temporal fix strength={strength}");
    }
    // Order: temporal_fix_before_upscale is written either way while temporal fix is on.
    foreach (bool before in new[] { true, false })
    {
        chain.TemporalFixBeforeUpscale = before;
        string full = Path.Combine(data, $"tfix-before-{before}.conf");
        vm.WriteAnimeJaNaiConf(full);
        if (!Section(full).Contains($"chain_1_temporal_fix_before_upscale={(before ? "yes" : "no")}\n"))
            throw new Exception($"Full config lacks temporal_fix_before_upscale={before}");
        if (vm.ReadAnimeJaNaiConf(full).UpscaleSlots.First(s => s.SlotNumber == "1").Chains[0].TemporalFixBeforeUpscale != before)
            throw new Exception($"Full config lost temporal fix before upscale={before}");
        string profile = Path.Combine(data, $"tfix-before-profile-{before}.conf");
        vm.WriteAnimeJaNaiCurrentProfileConf(profile);
        chain.TemporalFixBeforeUpscale = !before;
        vm.ReadAnimeJaNaiConfToCurrentSlot(profile, false);
        chain = vm.CurrentSlot.Chains[0];
        if (chain.TemporalFixBeforeUpscale != before)
            throw new Exception($"Profile import lost temporal fix before upscale={before}");
        Console.WriteLine($"PASS temporal fix before upscale={before}");
    }
    chain.TemporalFixBeforeUpscale = UpscaleChain.DefaultTemporalFixBeforeUpscale;

    chain.EnableTemporalFix = false;
    string offAgain = Path.Combine(data, "tfix-off-again.conf");
    vm.WriteAnimeJaNaiConf(offAgain);
    if (Section(offAgain) != Section(off))
        throw new Exception("Turning temporal fix off must restore the original config");
    Console.WriteLine("PASS temporal fix off restores the config");

    // Upscaling off: chain_N_upscale=no, the models stay where they are.
    chain.EnableUpscale = false;
    chain.EnableTemporalFix = true;
    chain.TemporalFixStrength = 2;
    string noUpscale = Path.Combine(data, "no-upscale.conf");
    vm.WriteAnimeJaNaiConf(noUpscale);
    string noUpscaleText = Section(noUpscale);
    if (!noUpscaleText.Contains("chain_1_upscale=no\n") || !noUpscaleText.Contains("chain_1_model_1_name=upscaler\n") ||
        !noUpscaleText.Contains($"chain_1_temporal_fix_model={MainWindowViewModel.TemporalFixModelName(2)}\n"))
        throw new Exception($"Upscaling off must write upscale=no and keep the models:\n{noUpscaleText}");
    var rereadOff = vm.ReadAnimeJaNaiConf(noUpscale).UpscaleSlots.First(s => s.SlotNumber == "1").Chains[0];
    if (rereadOff.EnableUpscale || !rereadOff.EnableTemporalFix || rereadOff.Models.Count != 1 || rereadOff.Models[0].Name != "upscaler")
        throw new Exception("Full config lost upscaling off");
    string noUpscaleProfile = Path.Combine(data, "no-upscale-profile.conf");
    vm.WriteAnimeJaNaiCurrentProfileConf(noUpscaleProfile);
    vm.ReadAnimeJaNaiConfToCurrentSlot(noUpscaleProfile, false);
    chain = vm.CurrentSlot.Chains[0];
    if (chain.EnableUpscale || chain.Models.Count != 1 || chain.Models[0].Name != "upscaler")
        throw new Exception("Profile import lost upscaling off");
    chain.EnableUpscale = true;
    chain.EnableTemporalFix = false;
    string upscaleAgain = Path.Combine(data, "upscale-again.conf");
    vm.WriteAnimeJaNaiConf(upscaleAgain);
    if (Section(upscaleAgain) != Section(off))
        throw new Exception("Turning upscaling back on must restore the original config");
    Console.WriteLine("PASS upscaling off keeps the models and round-trips");

    // A temporalfix model in the model list (written by hand) is just a model.
    string hand = Path.Combine(data, "tfix-hand.conf");
    File.WriteAllText(hand,
        "[global]\nconfig_version=3\n" +
        "[slot_1]\nprofile_name=Trailing\nchain_1_model_1_name=upscaler\nchain_1_model_2_name=temporalfix_s3_v1_op18_fp16\n");
    var trailing = vm.ReadAnimeJaNaiConf(hand).UpscaleSlots.First(s => s.SlotNumber == "1").Chains[0];
    if (trailing.EnableTemporalFix || trailing.Models.Count != 2 || !trailing.Models[1].AllModels.Contains("temporalfix_s3_v1_op18_fp16"))
        throw new Exception("A temporalfix model in the model list must stay a normal, selectable model");
    if (trailing.Models[0].AllModels.Any(m => m.StartsWith("temporalfix")))
        throw new Exception("Temporal fix models must not be offered in the model list");
    Console.WriteLine("PASS hand-written temporalfix model stays a model");
    return 0;
}
catch (Exception ex)
{
    Console.Error.WriteLine(ex);
    return 1;
}
