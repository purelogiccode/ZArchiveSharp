using System.Reflection;
using System.Text;

namespace ZArchiveSharp.Tests;

/// <summary>
/// In-process checks for the CLI's logging helpers. The CLI is normally
/// exercised as a child process; these load its assembly only to prove the
/// "logging never throws" contract when the console itself is broken.
/// </summary>
public sealed class CliLogTests
{
    private sealed class ThrowingWriter : TextWriter
    {
        public override Encoding Encoding => Encoding.UTF8;

        public override void Write(char value)
        {
            throw new IOException("broken pipe");
        }

        public override void Write(string? value)
        {
            throw new IOException("broken pipe");
        }

        public override void Write(ReadOnlySpan<char> buffer)
        {
            throw new IOException("broken pipe");
        }
    }

    private static Type? LoadCliType(string name)
    {
        var assemblyPath = FindCliAssembly();
        if (assemblyPath is null)
        {
            return null;
        }

        return Assembly.LoadFrom(assemblyPath).GetType(name, throwOnError: true);
    }

    // Unlike a process launch (any CLI build works), reflection needs the CLI
    // assembly for the runtime THIS test host runs on.
    private static string? FindCliAssembly()
    {
        var config = AppContext.BaseDirectory.Contains("Release", StringComparison.OrdinalIgnoreCase)
            ? "Release"
            : "Debug";
        var tfm = $"net{Environment.Version.Major}.0";
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (var i = 0; i < 8 && dir is not null; i++, dir = dir.Parent)
        {
            if (!File.Exists(Path.Combine(dir.FullName, "CSharp_ZArchiveSharp.sln")))
            {
                continue;
            }

            var dll = Path.Combine(dir.FullName, "ZArchiveSharp.Cli", "bin", config, tfm, "ZArchiveSharp.Cli.dll");
            return File.Exists(dll) ? dll : null;
        }

        return null;
    }

    [Fact]
    public void Progress_BrokenConsole_DoesNotThrow()
    {
        var cliLog = LoadCliType("ZArchiveSharp.Cli.CliLog");
        if (cliLog is null)
        {
            return;
        }

        var progress = cliLog.GetMethod("Progress", BindingFlags.Public | BindingFlags.Static)!;

        var original = Console.Out;
        try
        {
            Console.SetOut(new ThrowingWriter());
            // Pre-fix the unguarded Console.Write threw IOException (wrapped
            // here in TargetInvocationException) and could abort a pack whose
            // progress callback was running.
            progress.Invoke(null, ["progress line"]);
        }
        finally
        {
            Console.SetOut(original);
        }
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(null, false)]
    public void BugReportSink_UserErrorTagIsFiltered(bool? tag, bool expected)
    {
        var assemblyPath = FindCliAssembly();
        if (assemblyPath is null)
        {
            return;
        }

        var sink = Assembly.LoadFrom(assemblyPath).GetType("ZArchiveSharp.Cli.BugReportSink", true)!;
        var filter = sink.GetMethod("IsUserError", BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(filter);
        var logEvent = CreateLogEvent(assemblyPath, tag);

        // Usage/input errors are tagged at the source so the sink can keep
        // them off the bug-report API; everything else (and a missing tag)
        // stays reportable.
        Assert.Equal(expected, (bool)filter.Invoke(null, [logEvent])!);
    }

    private static object CreateLogEvent(string cliAssemblyPath, bool? userErrorTag)
    {
        var dir = Path.GetDirectoryName(cliAssemblyPath)!;
        var serilog = Assembly.LoadFrom(Path.Combine(dir, "Serilog.dll"));
        var level = Enum.Parse(serilog.GetType("Serilog.Events.LogEventLevel", true)!, "Error");

        var parserType = serilog.GetType("Serilog.Parsing.MessageTemplateParser", true)!;
        var parser = Activator.CreateInstance(parserType)!;
        var template = parserType.GetMethod("Parse", [typeof(string)])!.Invoke(parser, ["test"])!;

        var propertyType = serilog.GetType("Serilog.Events.LogEventProperty", true)!;
        var properties = Array.CreateInstance(propertyType, userErrorTag.HasValue ? 1 : 0);
        if (userErrorTag.HasValue)
        {
            var scalarType = serilog.GetType("Serilog.Events.ScalarValue", true)!;
            var scalar = Activator.CreateInstance(scalarType, [userErrorTag.Value])!;
            properties.SetValue(Activator.CreateInstance(propertyType, ["UserError", scalar]), 0);
        }

        var eventType = serilog.GetType("Serilog.Events.LogEvent", true)!;
        var enumerableType = typeof(IEnumerable<>).MakeGenericType(propertyType);
        var ctor = eventType.GetConstructor(
            [typeof(DateTimeOffset), level.GetType(), typeof(Exception), template.GetType(), enumerableType])!;
        return ctor.Invoke([DateTimeOffset.UtcNow, level, null, template, properties]);
    }

    [Theory]
    [InlineData(@"C:\Users\bob\game.zar", "bob", @"C:\Users\bob", "%USERPROFILE%\\game.zar")]
    [InlineData("run application now", "app", "", "run application now")]
    [InlineData("run app now", "app", "", "run [user] now")]
    [InlineData("abacus and ab", "ab", "", "abacus and [user]")]
    [InlineData("u is short", "u", "", "[user] is short")]
    [InlineData("%USERPROFILE%\\x", "userprofile", "", "%USERPROFILE%\\x")]
    public void BugReportFormatter_SanitizeMasksWholeUserName(
        string value, string userName, string profilePath, string expected)
    {
        var formatter = LoadCliType("ZArchiveSharp.Cli.BugReportFormatter");
        if (formatter is null)
        {
            return;
        }

        // Pre-fix usernames shorter than 3 chars were never masked and any
        // 3+ char username was replaced as a plain substring ("app" broke
        // "application"), so this is both an under- and over-redaction fix.
        var method = formatter.GetMethod("Sanitize", BindingFlags.NonPublic | BindingFlags.Static, null,
            [typeof(string), typeof(string), typeof(string)], null);
        Assert.NotNull(method);
        Assert.Equal(expected, (string)method.Invoke(null, [value, userName, profilePath])!);
    }

    [Theory]
    [InlineData("https://github.com/purelogiccode/ZArchiveSharp", true)]
    [InlineData("http://example.com/asset.zip", true)]
    [InlineData("file:///C:/Windows/System32/calc.exe", false)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("not a url", false)]
    [InlineData(null, false)]
    public void UpdateChecker_ShellOpenAcceptsOnlyWebUrls(string? url, bool expected)
    {
        var updateChecker = LoadCliType("ZArchiveSharp.Cli.UpdateChecker");
        if (updateChecker is null)
        {
            return;
        }

        // Pre-fix OpenBrowser handed whatever the API returned to
        // UseShellExecute; the validator is new.
        var method = updateChecker.GetMethod("IsWebUrl", BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(method);
        Assert.Equal(expected, (bool)method.Invoke(null, [url])!);
    }
}