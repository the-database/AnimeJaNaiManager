// TensorRT's folder from the shared pack store's aji-runtime.json (the Manager's "TensorRT installed"
// check), and the built-in CUDA kernels beside libaji. Exits nonzero on failure.
using AnimeJaNaiConfEditor.Services;

static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }

string root = Path.Combine(Path.GetTempPath(), $"ajm-runtime-packs-{Guid.NewGuid():N}");
string inference = Path.Combine(root, "inference");
string store = Path.Combine(root, "store", "trt-runtime", "11.4");
string nvinfer = OperatingSystem.IsWindows() ? "nvinfer_11.dll" : "libnvinfer.so.11";
Directory.CreateDirectory(inference);
Directory.CreateDirectory(store);
try
{
    // without the file: the inference folder
    Check(RuntimePacks.TrtDirectory(inference) == inference, "no file: the inference folder");
    Check(!RuntimePacks.TrtInstalled(inference), "nothing installed yet");
    File.WriteAllText(Path.Combine(inference, nvinfer), "x");
    Check(RuntimePacks.TrtInstalled(inference), "TensorRT in the inference folder (before the store)");
    File.Delete(Path.Combine(inference, nvinfer));

    // the file names the store's pack
    File.WriteAllText(Path.Combine(inference, "aji-runtime.json"),
        "{\"format\": 1, \"trt\": " + System.Text.Json.JsonSerializer.Serialize(store) + "}");
    Check(RuntimePacks.TrtDirectory(inference) == Path.GetFullPath(store), "the store's TensorRT pack");
    Check(!RuntimePacks.TrtInstalled(inference), "the named pack is empty");
    File.WriteAllText(Path.Combine(store, nvinfer), "x");
    Check(RuntimePacks.TrtInstalled(inference), "TensorRT in the store's pack");

    // relative to the file's folder, as libaji reads it
    File.WriteAllText(Path.Combine(inference, "aji-runtime.json"), "{\"format\": 1, \"trt\": \"../store/trt-runtime/11.4\"}");
    Check(RuntimePacks.TrtDirectory(inference) == Path.GetFullPath(store), "a relative path");

    // an unreadable file counts as no file
    File.WriteAllText(Path.Combine(inference, "aji-runtime.json"), "{ not json");
    Check(RuntimePacks.TrtDirectory(inference) == inference, "an unreadable file");

    // the built-in CUDA kernels: aji_cuda beside libaji in the inference folder, never in the store
    string ajiCuda = OperatingSystem.IsWindows() ? "aji_cuda.dll" : "libaji_cuda.so";
    Check(!RuntimePacks.CudaNativeInstalled(inference), "no aji_cuda yet");
    File.WriteAllText(Path.Combine(store, ajiCuda), "x");
    File.WriteAllText(Path.Combine(inference, "aji-runtime.json"),
        "{\"format\": 1, \"trt\": " + System.Text.Json.JsonSerializer.Serialize(store) + "}");
    Check(!RuntimePacks.CudaNativeInstalled(inference), "aji_cuda in the TensorRT pack doesn't count");
    File.WriteAllText(Path.Combine(inference, OperatingSystem.IsWindows() ? "libaji_cuda.so" : "aji_cuda.dll"), "x");
    Check(!RuntimePacks.CudaNativeInstalled(inference), "the other platform's file doesn't count");
    File.WriteAllText(Path.Combine(inference, ajiCuda), "x");
    Check(RuntimePacks.CudaNativeInstalled(inference), "aji_cuda beside libaji");
    // and it is independent of TensorRT
    File.Delete(Path.Combine(store, nvinfer));
    Check(RuntimePacks.CudaNativeInstalled(inference) && !RuntimePacks.TrtInstalled(inference), "the built-in kernels without TensorRT");
    Console.WriteLine("runtime packs tests passed");
}
finally
{
    Directory.Delete(root, true);
}
