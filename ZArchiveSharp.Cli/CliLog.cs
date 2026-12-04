using Serilog;
using Serilog.Events;

namespace ZArchiveSharp.Cli;

/// <summary>
/// Single logging front-end for the CLI binary: every message flows through
/// Serilog (plain-line console sink for oracle-parity stdout/stderr bytes,
/// bug-report sink for Warning+). Stdout vs stderr is chosen per call, so
/// binary-stdout modes stay uncorrupted. Logging never throws: a broken
/// console still yields the normal exit code, never a logging crash.
/// </summary>
internal static class CliLog
{
    /// <summary>Serilog property forcing an event to stderr.</summary>
    internal const string StderrProperty = "ToStderr";

    /// <summary>Serilog property keeping an event off the console.</summary>
    internal const string SilentProperty = "NoConsole";

    /// <summary>Informational line on stdout (normal chatter).</summary>
    public static void Out(string message)
    {
        Emit(LogEventLevel.Information, stderr: false, message);
    }

    /// <summary>Blank line on stdout.</summary>
    public static void Out()
    {
        Out(string.Empty);
    }

    /// <summary>
    /// Warning on stdout for an expected usage error (currently the oracle
    /// "Too many paths specified" parity line): shown, but not reported as a
    /// defect.
    /// </summary>
    public static void WarnToStdout(string message)
    {
        Emit(LogEventLevel.Warning, stderr: false, message, userError: true);
    }

    /// <summary>Error line on stderr (reported to the bug API).</summary>
    public static void Err(string message)
    {
        Emit(LogEventLevel.Error, stderr: true, message);
    }

    /// <summary>Error line on stderr, attaching <paramref name="ex"/> when one was captured.</summary>
    public static void Err(string message, Exception? ex)
    {
        if (ex is null)
        {
            Err(message);
        }
        else
        {
            Emit(LogEventLevel.Error, stderr: true, message, ex);
        }
    }

    /// <summary>
    /// Expected user/usage/input/environment error on stderr: displayed
    /// normally, but tagged so the bug-report sink does not file it as an
    /// application defect.
    /// </summary>
    public static void UserError(string message)
    {
        Emit(LogEventLevel.Error, stderr: true, message, userError: true);
    }

    /// <summary>
    /// Expected user/usage/input/environment error on stderr with its
    /// captured exception (still not reported as an application defect).
    /// </summary>
    public static void UserError(string message, Exception? ex)
    {
        if (ex is null)
        {
            UserError(message);
        }
        else
        {
            Emit(LogEventLevel.Error, stderr: true, message, ex, userError: true);
        }
    }

    /// <summary>Informational line on stderr (cancels, binary-stdout chatter: not reported).</summary>
    public static void InfoToStderr(string message)
    {
        Emit(LogEventLevel.Information, stderr: true, message);
    }

    /// <summary>Fatal line on stderr with its exception attached (always reported).</summary>
    public static void Fatal(string message, Exception ex)
    {
        try
        {
            Log.ForContext(StderrProperty, true).Fatal(ex, "{Msg:l}", message);
        }
        catch (Exception fatalEx)
        {
            // Logging must never crash the CLI; there is nowhere to report a logging failure to.
            _ = fatalEx;
        }
    }

    /// <summary>
    /// Inline progress fragment (no newline, <c>\r</c>-style): written to the
    /// console as-is and recorded as a Serilog debug event (never reported).
    /// </summary>
    public static void Progress(string text)
    {
        try
        {
            Log.ForContext(SilentProperty, true).Debug("{Msg:l}", text);
            Console.Write(text);
        }
        catch (Exception progressEx)
        {
            // Logging must never crash the CLI (a broken stdout pipe would
            // otherwise abort the pack whose progress callback is running).
            _ = progressEx;
        }
    }

    private static void Emit(
        LogEventLevel level, bool stderr, string message, Exception? ex = null, bool userError = false)
    {
        try
        {
            var logger = Log.ForContext(StderrProperty, stderr);
            if (userError)
            {
                logger = logger.ForContext(BugReportSink.UserErrorProperty, true);
            }

            logger.Write(level, ex, "{Msg:l}", message);
        }
        catch (Exception emitEx)
        {
            // Logging must never crash the CLI; there is nowhere to report a logging failure to.
            _ = emitEx;
        }
    }
}