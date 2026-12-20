using System.Diagnostics;
using System.IO.Pipes;
using System.Security.Principal;
using System.Text.Json;
using KotorinToys;

internal static class ReplacementTests
{
    public static async Task<int> Serve(string id, string mode)
    {
        var pipeName = "KotorinToys." + WindowsIdentity.GetCurrent().User!.Value + "." + id;
        while (true)
        {
            using var server = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            await server.WaitForConnectionAsync();
            using var reader = new StreamReader(server, leaveOpen: true);
            using var writer = new StreamWriter(server, leaveOpen: true) { AutoFlush = true };
            var request = await reader.ReadLineAsync() ?? "";
            var stop = request != "status" && JsonDocument.Parse(request).RootElement.GetProperty("command").GetString() == "stop";
            var pid = mode == "spoof" ? Environment.ProcessId + 1 : Environment.ProcessId;
            if (stop && mode == "close-before-reply") return 0;
            if (stop && mode == "flush-after-disconnect")
            {
                server.Disconnect();
                await Task.Delay(3800);
                return 0;
            }
            await writer.WriteLineAsync(JsonSerializer.Serialize(new { pid, ready = true, protocolVersion = 2,
                result = stop && mode != "completed" ? mode == "refuse" ? "refused" : "accepted" : "completed", detail = stop && mode == "refuse" ? "テスト用の終了拒否" : "", launchOrigin = "standalone" }));
            if (stop && mode != "refuse") return 0;
        }
    }

    public static async Task Run(string root, string fixtures, Action<bool, string> check)
    {
        var directory = Path.Combine(fixtures, "replacement");
        var oldRoot = Path.Combine(directory, "old"); var newRoot = Path.Combine(directory, "new");
        Directory.CreateDirectory(Path.Combine(oldRoot, "data")); Directory.CreateDirectory(newRoot);
        var tool = new ToolDefinition("ss-capture", "SSCapture", "SSCapture.exe", "README.md");
        var source = Path.Combine(oldRoot, "SSCapture.exe"); var target = Path.Combine(newRoot, "SSCapture.exe");
        var oldSettings = Path.Combine(oldRoot, "data/settings.json");
        var newSettings = Path.Combine(newRoot, "data/settings.json");
        File.WriteAllText(oldSettings, "元の設定");
        File.WriteAllText(Path.Combine(oldRoot, "data/last-region.json"), "元の履歴");
        ReplacementData.Preserve(tool, source, target);
        check(File.ReadAllText(oldSettings) == "元の設定" && File.ReadAllText(newSettings) == "元の設定" &&
            File.ReadAllText(Path.Combine(newRoot, "data/last-region.json")) == "元の履歴", "別配置の既知の設定と履歴を元を残して引き継ぐ");
        File.WriteAllText(newSettings, "導入先の設定");
        try { ReplacementData.Preserve(tool, source, target); check(false, "設定競合を検出"); }
        catch (IOException) { check(File.ReadAllText(oldSettings) == "元の設定" && File.ReadAllText(newSettings) == "導入先の設定", "設定競合は双方を上書きしない"); }

        // 親のテストEXEや並行実行を同名アプリとして検出しないように、試験ごとに固有名の子を使う。
        var fileName = $"KtFixture{Guid.NewGuid():N}.exe";
        var exe = Path.Combine(directory, fileName);
        foreach (var file in new[] { "KotorinToys.Tests.dll", "KotorinToys.Tests.deps.json",
            "KotorinToys.Tests.runtimeconfig.json", "KotorinToys.dll" })
            File.Copy(Path.Combine(AppContext.BaseDirectory, file), Path.Combine(directory, file));
        File.Copy(Path.Combine(AppContext.BaseDirectory, "KotorinToys.Tests.exe"), exe);
        check(File.Exists(exe), "隔離テスト用EXEがある");
        foreach (var mode in new[] { "good", "close-before-reply", "flush-after-disconnect", "completed", "refuse", "spoof" })
        {
            var id = "replacement-test-" + Guid.NewGuid().ToString("N");
            var start = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true };
            start.ArgumentList.Add("--replacement-fixture"); start.ArgumentList.Add(id); start.ArgumentList.Add(mode);
            using var process = Process.Start(start) ?? throw new IOException("隔離テスト用プロセスを起動できません。");
            try
            {
                var isolated = new ToolDefinition(id, "隔離テスト", "missing/" + fileName, "README.md",
                    InstalledExecutable: fileName, Capabilities: ["status", "stop"]);
                var manager = new ToolManager(root);
                await Task.Delay(800);
                var state = await manager.StatusForReplacement(isolated);
                if (mode == "spoof")
                {
                    check(state.State == "確認できない" && !process.HasExited, "管理窓口と応答のPID不一致は停止しない");
                    continue;
                }
                check(state.State == "実行中" && state.Pid == process.Id && state.RunningExecutable == exe && state.ProcessStartedAtUtc != null,
                    "別配置の実プロセスと管理窓口を照合：" + mode + " / " + state.State + " / " + state.Detail + " / " + state.RunningExecutable);
                if (mode == "flush-after-disconnect")
                {
                    // 台帳だけを既存の模擬製品から借り、通信とプロセスは固有名に限定する。
                    var product = ToolCatalog.Load(root).Single(t => t.Id == "smart-paste");
                    var registered = new InstallationState("導入済み", "0.1.3", directory, exe);
                    Process? next = null;
                    try
                    {
                        var coordinator = new ToolUpdateCoordinator(_ => registered,
                            _ => manager.StatusForReplacement(isolated), _ => throw new InvalidOperationException(),
                            async (_, _) =>
                            {
                                start.ArgumentList[2] = "good";
                                next = Process.Start(start)!;
                                await Task.Delay(800);
                                return await manager.StatusForReplacement(isolated);
                            },
                            (_, _, _) =>
                            {
                                check(process.HasExited, "旧プロセスが終了した後だけ更新する");
                                File.Copy(Path.Combine(AppContext.BaseDirectory, "KotorinToys.Tests.exe"), exe, true);
                                registered = registered with { Version = "0.1.4" };
                                return Task.FromResult(new InstallResult(product.Id, "update", "成功", "模擬更新"));
                            }, stopExpected: (_, expected) => manager.StopForReplacement(isolated, expected));
                        var result = await coordinator.Run(product, Path.Combine(fixtures, "installer", "packages.json"), updateOnly: true);
                        check(result.State == "成功" && next is { HasExited: false } && next.Id != process.Id &&
                            registered.Version == "0.1.4", "通信切断後の保存を待ってEXEを差し替え、別PIDで管理通信が復帰：" + result.Detail);
                    }
                    finally
                    {
                        if (next != null)
                        {
                            using (next)
                            {
                                if (!next.HasExited)
                                {
                                    var running = await manager.StatusForReplacement(isolated);
                                    if (running.Pid == next.Id) await manager.StopForReplacement(isolated, running);
                                }
                                if (!next.HasExited) { next.Kill(); await next.WaitForExitAsync(); }
                            }
                        }
                    }
                    continue;
                }
                var stopped = await manager.StopForReplacement(isolated, state);
                if (mode != "refuse")
                    check(stopped.State == "停止中" && process.HasExited, "照合した実プロセスの終了を確認：" + mode + " / " + stopped.Detail);
                else
                    check(stopped.State == "実行中" && stopped.Detail.Contains("終了拒否") && !process.HasExited, "終了拒否時にプロセスを残す");
            }
            finally
            {
                if (!process.HasExited) { process.Kill(); await process.WaitForExitAsync(); }
            }
        }
    }
}
