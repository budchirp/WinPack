using System.ComponentModel;
using System.Diagnostics;
using WinPack.Core.Exceptions;

namespace WinPack.Infrastructure.Processes;

internal sealed record ProcessResult(int ExitCode, string StandardOutput, string StandardError);

internal static class ProcessRunner
{
    public static async Task<ProcessResult> RunAsync(
        ProcessStartInfo processStartInfo,
        string processDescription,
        CancellationToken cancellationToken)
    {
        Process? process;
        try
        {
            process = Process.Start(processStartInfo);
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException)
        {
            throw new WinPackException($"{processDescription} could not be started. {exception.Message}", exception);
        }

        if (process is null)
        {
            throw new WinPackException($"{processDescription} could not be started.");
        }

        using (process)
        {
            var standardOutputTask = process.StandardOutput.ReadToEndAsync();
            var standardErrorTask = process.StandardError.ReadToEndAsync();

            try
            {
                await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                TryKillProcess(process);
                await IgnoreStreamErrorsAsync(Task.WhenAll(standardOutputTask, standardErrorTask)).ConfigureAwait(false);
                throw;
            }

            var standardOutput = await standardOutputTask.ConfigureAwait(false);
            var standardError = await standardErrorTask.ConfigureAwait(false);
            return new ProcessResult(process.ExitCode, standardOutput, standardError);
        }
    }

    private static void TryKillProcess(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException or NotSupportedException)
        {
        }
    }

    private static async Task IgnoreStreamErrorsAsync(Task streamTask)
    {
        try
        {
            await streamTask.ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException or OperationCanceledException)
        {
        }
    }
}
