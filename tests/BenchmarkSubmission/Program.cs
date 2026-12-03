using System.Text.Json;
using AnimeJaNaiConfEditor.Services;

static void Check(bool condition, string message)
{
    if (!condition) throw new Exception(message);
}

string file = Path.GetTempFileName();
try
{
    const string table = "\n|fps|768x576|1920x1080|\n|-|-|-|\n|Balanced|448.70|138.46|\n|Performance|571.98|229.74|\n";
    const string title = "AnimeJaNai benchmark v2 - backend: TensorRT\n";
    string header(string json) => BenchmarkMeasurement.Header + json + "\n";
    foreach (string resolution in new[] { "2560x1440", "3840x2160" })
    {
        var measurement = new { method = "mpv-output-trace-v2", mode = "native-display", output_resolution = resolution, display_hz = 143.997 };
        File.WriteAllText(file, title + header(JsonSerializer.Serialize(measurement)) + table);
        var sub = BenchmarkSubmission.FromBenchmarkFile(file);
        Check(sub.Schema == 2 && sub.Backend == "TensorRT", "Parse v2 schema and backend.");
        Check(sub.Results["Balanced"]["1920x1080"] == 138.46, "Preserve canonical table cells.");
        using var json = JsonDocument.Parse(sub.ToPreviewJson());
        Check(json.RootElement.GetProperty("measurement").GetProperty("output_resolution").GetString() == resolution,
            "Keep the measured screen, independently of the machine submitting the file.");
        Check(sub.Measurement!.Description.Contains(resolution), "Show output resolution in the submission preview.");
    }
    // The runner's measured GPU (aji v0.22.0+) is read, and isn't sent as part of the measurement.
    File.WriteAllText(file, title + header("""{"method":"mpv-output-trace-v2","mode":"native-display","output_resolution":"3840x2160","display_hz":160,"gpu":"AMD Radeon RX 7600S"}""") + table);
    var measured = BenchmarkSubmission.FromBenchmarkFile(file);
    Check(measured.MeasuredGpu == "AMD Radeon RX 7600S", "Read the measured GPU from the metadata.");
    using (var preview = JsonDocument.Parse(measured.ToPreviewJson()))
        Check(!preview.RootElement.GetProperty("measurement").TryGetProperty("gpu", out _), "Keep the measurement shape the proxy validates.");
    File.WriteAllText(file, title + header("""{"method":"mpv-output-trace-v2","mode":"pipeline"}""") + table);
    Check(BenchmarkSubmission.FromBenchmarkFile(file).MeasuredGpu == "", "No measured GPU from older runners.");
    File.WriteAllText(file, title + header("""{"method":"mpv-output-trace-v2","mode":"pipeline"}""") + table);
    var pipeline = BenchmarkSubmission.FromBenchmarkFile(file);
    Check(pipeline.Measurement!.OutputResolution == null && pipeline.Schema == 2, "Pipeline has no display target.");

    // native_kernels (runner from 3.12.2) is forwarded for TensorRT and shown in the preview.
    foreach (bool nativeKernels in new[] { true, false })
    {
        File.WriteAllText(file, title + header($$"""{"method":"mpv-output-trace-v2","mode":"pipeline","native_kernels":{{(nativeKernels ? "true" : "false")}}}""") + table);
        var sub = BenchmarkSubmission.FromBenchmarkFile(file);
        Check(sub.Measurement!.NativeKernels == nativeKernels, "Read native_kernels.");
        using var json = JsonDocument.Parse(sub.ToPreviewJson());
        Check(json.RootElement.GetProperty("measurement").GetProperty("native_kernels").GetBoolean() == nativeKernels,
            "Send native_kernels with the measurement.");
        Check(sub.Measurement.EngineDescription == (nativeKernels ? "Native GPU kernels" : "TensorRT engines"), "Describe the engine.");
    }
    using (var older = JsonDocument.Parse(pipeline.ToPreviewJson()))
        Check(!older.RootElement.GetProperty("measurement").TryGetProperty("native_kernels", out _), "Older runners send no native_kernels.");
    File.WriteAllText(file, "AnimeJaNai benchmark v2 - backend: DirectML\n" + header("""{"method":"mpv-output-trace-v2","mode":"pipeline","native_kernels":true}""") + table);
    Check(BenchmarkSubmission.FromBenchmarkFile(file).Measurement!.NativeKernels == null, "native_kernels only applies to TensorRT.");

    // The runner writes the conf's backend= as it is: the CUDA backend's names (backend=CUDA from
    // Manager 0.16.0, cuda-native, any case of TensorRT) are filed as the catalog's "TensorRT", with
    // native_kernels; other backends are sent as they are.
    foreach (string name in new[] { "CUDA", "cuda", "CUDA-Native", "cuda-native", "tensorrt", "TENSORRT" })
    {
        File.WriteAllText(file, $"AnimeJaNai benchmark v2 - backend: {name}\n" + header("""{"method":"mpv-output-trace-v2","mode":"pipeline","native_kernels":true}""") + table);
        var sub = BenchmarkSubmission.FromBenchmarkFile(file);
        Check(sub.Backend == "TensorRT" && sub.Measurement!.NativeKernels == true, $"backend: {name} is submitted as TensorRT with native_kernels.");
        using var json = JsonDocument.Parse(sub.ToPreviewJson());
        Check(json.RootElement.GetProperty("backend").GetString() == "TensorRT", $"backend: {name} in the JSON.");
    }
    foreach (string name in new[] { "DirectML", "ncnn", "Vulkan", "TensorRT-RTX" })
    {
        File.WriteAllText(file, $"AnimeJaNai benchmark v2 - backend: {name}\n" + header("""{"method":"mpv-output-trace-v2","mode":"pipeline"}""") + table);
        Check(BenchmarkSubmission.FromBenchmarkFile(file).Backend == name, $"backend: {name} is sent as it is.");
    }

    File.WriteAllText(file, "AnimeJaNai playback benchmark - backend: TensorRT\n" + table);
    var legacy = BenchmarkSubmission.FromBenchmarkFile(file);
    Check(legacy.Schema == 1 && legacy.Measurement == null, "Legacy must not inherit current screen or stale metadata.");
    Check(!legacy.ToPreviewJson().Contains("measurement"), "Omit legacy metadata.");

    foreach (string metadata in new[] { "", header("""{"method":"mpv-output-trace-v2","mode":"native-display"}""") })
    {
        File.WriteAllText(file, title + metadata + table);
        try { BenchmarkSubmission.FromBenchmarkFile(file); throw new Exception("Incomplete v2 data must not be submitted as legacy."); }
        catch (InvalidDataException) { }
    }
    // Optional actual runner artifacts exercise the same parser without sending data.
    foreach (string actual in args)
    {
        var sub = BenchmarkSubmission.FromBenchmarkFile(actual);
        Check(sub.Schema == 2 && sub.HasResults, "Actual runner result must be a complete v2 submission.");
        Console.WriteLine(sub.Measurement!.Description);
    }
    Console.WriteLine("Benchmark submission checks passed.");
}
finally { File.Delete(file); }
