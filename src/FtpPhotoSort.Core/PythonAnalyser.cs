using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace FtpPhotoSort.Core;

/// <summary>
/// Optional bridge to <c>python/ftp_analyse.py</c>, which uses OpenCV for face and open-eye detection
/// and full-resolution sharpness. The app works without it; this only improves "best shot" suggestions.
/// </summary>
public sealed class PythonAnalyser
{
    private readonly string _exe;
    private readonly string[] _prefixArgs;
    private readonly string _scriptPath;

    private PythonAnalyser(string exe, string[] prefixArgs, string scriptPath)
    {
        _exe = exe;
        _prefixArgs = prefixArgs;
        _scriptPath = scriptPath;
    }

    public string Description => string.Join(' ', _prefixArgs.Prepend(_exe));

    /// <summary>
    /// Finds a Python that can run the helper with OpenCV installed.
    /// Returns null and a reason when none is usable.
    /// </summary>
    public static async Task<(PythonAnalyser? analyser, string message)> CreateAsync(string scriptPath, string? configuredPython, CancellationToken ct = default)
    {
        if (!File.Exists(scriptPath)) return (null, $"Helper script not found: {scriptPath}");

        var candidates = new List<(string exe, string[] args)>();
        if (!string.IsNullOrWhiteSpace(configuredPython)) candidates.Add((configuredPython.Trim('"'), Array.Empty<string>()));
        if (OperatingSystem.IsWindows()) candidates.Add(("py", new[] { "-3" }));
        candidates.Add(("python", Array.Empty<string>()));
        candidates.Add(("python3", Array.Empty<string>()));

        string lastError = "Python 3 was not found.";
        foreach (var (exe, args) in candidates)
        {
            var analyser = new PythonAnalyser(exe, args, scriptPath);
            try
            {
                var (code, output, error) = await analyser.RunAsync(new[] { "--check" }, stdin: null, onLine: null, ct, TimeSpan.FromSeconds(30));
                if (code == 0) return (analyser, output.Trim());
                lastError = string.IsNullOrWhiteSpace(error) ? output.Trim() : error.Trim();
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or TimeoutException)
            {
                // Not installed under this name; try the next.
            }
        }
        return (null, lastError);
    }

    private sealed record Result
    {
        [JsonPropertyName("path")] public string? Path { get; init; }
        [JsonPropertyName("error")] public string? Error { get; init; }
        [JsonPropertyName("faces")] public int Faces { get; init; }
        [JsonPropertyName("faces_open_eyes")] public int FacesOpenEyes { get; init; }
        [JsonPropertyName("face_sharpness")] public double? FaceSharpness { get; init; }
        [JsonPropertyName("sharpness")] public double? Sharpness { get; init; }
    }

    /// <summary>Analyses the given image files. Files the helper can't read are left out of the result.</summary>
    public async Task<Dictionary<string, ExtendedAnalysis>> AnalyseAsync(
        IReadOnlyList<string> paths, IProgress<int>? progress, CancellationToken ct)
    {
        var results = new Dictionary<string, ExtendedAnalysis>(AppPaths.Comparer);
        if (paths.Count == 0) return results;

        int done = 0;
        void OnLine(string line)
        {
            if (string.IsNullOrWhiteSpace(line) || line[0] != '{') return;
            Result? r;
            try { r = JsonSerializer.Deserialize<Result>(line); }
            catch (JsonException) { return; }
            if (r?.Path is null) return;
            done++;
            progress?.Report(done);
            if (r.Error is not null) return;
            lock (results)
            {
                results[r.Path] = new ExtendedAnalysis
                {
                    Faces = r.Faces,
                    FacesWithOpenEyes = r.FacesOpenEyes,
                    FaceSharpness = r.FaceSharpness,
                    Sharpness = r.Sharpness,
                };
            }
        }

        var stdin = string.Join('\n', paths) + "\n";
        await RunAsync(new[] { "--batch" }, stdin, OnLine, ct, timeout: null);
        return results;
    }

    private async Task<(int code, string output, string error)> RunAsync(
        string[] args, string? stdin, Action<string>? onLine, CancellationToken ct, TimeSpan? timeout)
    {
        var psi = new ProcessStartInfo(_exe)
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            StandardInputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
        };
        foreach (var a in _prefixArgs) psi.ArgumentList.Add(a);
        psi.ArgumentList.Add(_scriptPath);
        foreach (var a in args) psi.ArgumentList.Add(a);
        psi.Environment["PYTHONIOENCODING"] = "utf-8";
        psi.Environment["PYTHONUTF8"] = "1";

        using var process = Process.Start(psi) ?? throw new InvalidOperationException("Could not start Python.");
        var output = new StringBuilder();
        var error = new StringBuilder();

        var readOut = Task.Run(async () =>
        {
            string? line;
            while ((line = await process.StandardOutput.ReadLineAsync()) is not null)
            {
                output.AppendLine(line);
                onLine?.Invoke(line);
            }
        });
        var readErr = Task.Run(async () =>
        {
            string? line;
            while ((line = await process.StandardError.ReadLineAsync()) is not null) error.AppendLine(line);
        });

        if (stdin is not null) await process.StandardInput.WriteAsync(stdin);
        process.StandardInput.Close();

        using var timeoutCts = timeout is { } t ? new CancellationTokenSource(t) : new CancellationTokenSource();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, timeoutCts.Token);
        try
        {
            await process.WaitForExitAsync(linked.Token);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            if (timeoutCts.IsCancellationRequested && !ct.IsCancellationRequested) throw new TimeoutException();
            throw;
        }
        await Task.WhenAll(readOut, readErr);
        return (process.ExitCode, output.ToString(), error.ToString());
    }
}
