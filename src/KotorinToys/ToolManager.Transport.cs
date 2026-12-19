using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;

namespace KotorinToys;

internal sealed partial class ToolManager
{
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint serverProcessId);

    static string PipeName(ToolDefinition tool)
    {
        var pipeId = tool.Msix is { } msix ? tool.Id + "." + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(msix.FamilyName))).ToLowerInvariant() : tool.Id;
        // 保守用EXEでも使うため、WinFormsを含む受信側には依存しない。
        using var identity = WindowsIdentity.GetCurrent();
        return "KotorinToys." + identity.User!.Value + "." + pipeId;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool WaitNamedPipe(string name, uint timeout);

    // ERROR_FILE_NOT_FOUND のときだけ省略可能。使用中や権限不足は通常の照合へ戻す。
    static bool MissingPipe(ToolDefinition tool) =>
        !WaitNamedPipe(@"\\.\pipe\" + PipeName(tool), 1) && Marshal.GetLastWin32Error() == 2;

    public async Task<Reply> Send(ToolDefinition tool, string command, int? expectedPid = null, CancellationToken cancellation = default)
    {
        var name = PipeName(tool);
        using var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        deadline.CancelAfter(TimeSpan.FromSeconds(2));
        await pipe.ConnectAsync(deadline.Token);
        if (!GetNamedPipeServerProcessId(pipe.SafePipeHandle, out var serverPid) || serverPid == 0)
            throw new IOException("管理窓口のプロセスを確認できません。");
        if (expectedPid is { } expected && serverPid != expected)
            throw new IOException("管理窓口のプロセスが変わりました。操作を中止します。");
        using var reader = new StreamReader(pipe, leaveOpen: true);
        using var writer = new StreamWriter(pipe, leaveOpen: true)
        {
            AutoFlush = true
        };
        var request = command == "status" ? command : JsonSerializer.Serialize(new { command, expectedPid, requestId = Guid.NewGuid().ToString("N") });
        await writer.WriteLineAsync(request.AsMemory(), deadline.Token);
        var line = await reader.ReadLineAsync(deadline.Token) ?? throw new EndOfStreamException("管理窓口が応答する前に閉じました。");
        var reply = JsonSerializer.Deserialize<Reply>(line, ToolCatalog.Json) ?? throw new IOException("応答がありません。");
        if (reply.Pid != serverPid) throw new IOException("管理窓口と応答のプロセスが一致しません。");
        return reply;
    }
}
