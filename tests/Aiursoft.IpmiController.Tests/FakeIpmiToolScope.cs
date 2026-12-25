namespace Aiursoft.IpmiController.Tests;

internal sealed class FakeIpmiToolScope : IDisposable
{
    private readonly string _tempDir;
    private readonly string _logFile;
    private readonly string? _originalPath;

    private FakeIpmiToolScope(string scriptBody)
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"ipmi-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _logFile = Path.Combine(_tempDir, "invocations.log");

        var scriptPath = Path.Combine(_tempDir, "ipmitool");
        var fullScript =
            "#!/bin/bash\n" +
            $"printf '%s\\n' \"$*\" >> \"{_logFile}\"\n" +
            scriptBody + "\n";

        File.WriteAllText(scriptPath, fullScript);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(
                scriptPath,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
                UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
        }

        _originalPath = Environment.GetEnvironmentVariable("PATH");
        Environment.SetEnvironmentVariable("PATH", $"{_tempDir}{Path.PathSeparator}{_originalPath}");
    }

    public static FakeIpmiToolScope CreateAlwaysSucceed(string stdout = "", string stderr = "")
    {
        var escapedOut = EscapeForSingleQuotedBash(stdout);
        var escapedErr = EscapeForSingleQuotedBash(stderr);
        var body =
            $"printf '%s' '{escapedOut}'\n" +
            $"printf '%s' '{escapedErr}' >&2\n" +
            "exit 0";
        return new FakeIpmiToolScope(body);
    }

    public static FakeIpmiToolScope CreateAlwaysFail(int exitCode = 1, string stdout = "", string stderr = "ipmi error")
    {
        var escapedOut = EscapeForSingleQuotedBash(stdout);
        var escapedErr = EscapeForSingleQuotedBash(stderr);
        var body =
            $"printf '%s' '{escapedOut}'\n" +
            $"printf '%s' '{escapedErr}' >&2\n" +
            $"exit {exitCode}";
        return new FakeIpmiToolScope(body);
    }

    public static FakeIpmiToolScope CreateFailThenSucceed(int failCount, string successStdout = "ok", string failStderr = "transient error")
    {
        var escapedOut = EscapeForSingleQuotedBash(successStdout);
        var escapedErr = EscapeForSingleQuotedBash(failStderr);
        var body =
            "DIR=\"$(dirname \"$0\")\"\n" +
            "COUNTER_FILE=\"$DIR/counter\"\n" +
            "COUNT=0\n" +
            "if [ -f \"$COUNTER_FILE\" ]; then COUNT=$(cat \"$COUNTER_FILE\"); fi\n" +
            "COUNT=$((COUNT + 1))\n" +
            "echo \"$COUNT\" > \"$COUNTER_FILE\"\n" +
            $"if [ \"$COUNT\" -le {failCount} ]; then\n" +
            $"  printf '%s' '{escapedErr}' >&2\n" +
            "  exit 1\n" +
            "fi\n" +
            $"printf '%s' '{escapedOut}'\n" +
            "exit 0";
        return new FakeIpmiToolScope(body);
    }

    public static FakeIpmiToolScope CreateCustom(string bashBody)
    {
        return new FakeIpmiToolScope(bashBody);
    }

    public string[] GetInvocations()
    {
        if (!File.Exists(_logFile))
        {
            return [];
        }

        return File.ReadAllLines(_logFile);
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("PATH", _originalPath);
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }
        catch
        {
            // Ignore cleanup errors on temporary test directory.
        }
    }

    private static string EscapeForSingleQuotedBash(string input)
    {
        return input.Replace("'", "'\\''");
    }
}
