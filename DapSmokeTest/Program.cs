using DapProtocol;

internal static class Program
{
    private static DapConnection? _dap;
    private static CancellationTokenSource? _sessionCancellation;

    // launch responseはconfigurationDoneまで保留
    private static DapRequestEventArgs<DapLaunchArguments>? _launchRequest;

    public static async Task Main()
    {
        _sessionCancellation = new CancellationTokenSource();

        var transport = new StreamDapTransport(
            Console.OpenStandardInput(),
            Console.OpenStandardOutput(),
            leaveOpen: true);

        using var dap = new DapConnection(transport);
        _dap = dap;

        dap.InitializeReceived += OnInitializeAsync;
        dap.LaunchReceived += OnLaunchAsync;

        dap.SetBreakpointsReceived += OnSetBreakpointsAsync;
        dap.SetExceptionBreakpointsReceived += OnSetExceptionBreakpointsAsync;
        dap.ConfigurationDoneReceived += OnConfigurationDoneAsync;

        dap.ThreadsReceived += OnThreadsAsync;

        dap.TerminateReceived += OnTerminateAsync;
        dap.DisconnectReceived += OnDisconnectAsync;

        dap.HandlerException += (_, e) =>
        {
            // stdoutはDAP通信なので使用禁止。
            // 診断ログを出すならstderrへ。
            Console.Error.WriteLine(
                $"DAP handler error [{e.MessageName}]: {e.Exception}");
        };

        try
        {
            await dap.RunAsync(_sessionCancellation.Token);
        }
        catch (OperationCanceledException)
        {
            // 正常終了
        }
    }

    private static async Task OnInitializeAsync(
        object sender,
        DapRequestEventArgs<DapInitializeArguments> e)
    {
        await e.RespondAsync(
            new DapCapabilities
            {
                SupportsConfigurationDoneRequest = true,
                SupportsTerminateRequest = true
            });
    }

    private static async Task OnLaunchAsync(
        object sender,
        DapRequestEventArgs<DapLaunchArguments> e)
    {
        _launchRequest = e;

        // VS Codeへ
        // 「setBreakpoints等を送ってよい」
        // と通知
        await _dap!.SendInitializedEventAsync();
    }

    private static Task OnSetBreakpointsAsync(
        object sender,
        DapRequestEventArgs<DapSetBreakpointsArguments> e)
    {
        // Smoke Testなので全て有効として返すだけ
        var breakpoints =
            e.Arguments.Breakpoints?
                .Select(
                    x => new DapBreakpoint
                    {
                        Verified = true,
                        Line = x.Line
                    })
                .ToArray()
            ?? Array.Empty<DapBreakpoint>();

        return e.RespondAsync(
            new DapSetBreakpointsResponseBody
            {
                Breakpoints = breakpoints
            });
    }

    private static Task OnSetExceptionBreakpointsAsync(
        object sender,
        DapRequestEventArgs<DapSetExceptionBreakpointsArguments> e)
    {
        // 今回は何もしない
        return e.RespondAsync();
    }

    private static async Task OnConfigurationDoneAsync(
        object sender,
        DapRequestEventArgs<DapConfigurationDoneArguments> e)
    {
        await e.RespondAsync();

        // 保留していたlaunchへ応答
        if (_launchRequest is not null)
        {
            await _launchRequest.RespondAsync();
            _launchRequest = null;
        }

        // ★ Debug Consoleへの動作確認出力
        await _dap!.SendOutputEventAsync(
            "DAP Smoke Test: VS Codeとの通信に成功しました。\r\n",
            DapOutputCategory.Console);

        await _dap.SendOutputEventAsync(
            "initialize -> launch -> configurationDone を受信しました。\r\n",
            DapOutputCategory.Console);
    }

    private static Task OnThreadsAsync(
        object sender,
        DapRequestEventArgs<DapThreadsArguments> e)
    {
        // VS Codeがthreadsを要求してきても一応答えられるようにする
        return e.RespondAsync(
            new DapThreadsResponseBody
            {
                Threads =
                [
                    new DapThread
                    {
                        Id = 1,
                        Name = "Dummy Thread"
                    }
                ]
            });
    }

    private static async Task OnTerminateAsync(
        object sender,
        DapRequestEventArgs<DapTerminateArguments> e)
    {
        await e.RespondAsync();

        await _dap!.SendOutputEventAsync(
            "DAP Smoke Test: terminate受信\r\n",
            DapOutputCategory.Console);

        await _dap.SendTerminatedEventAsync();

        _sessionCancellation!.Cancel();
    }

    private static async Task OnDisconnectAsync(
        object sender,
        DapRequestEventArgs<DapDisconnectArguments> e)
    {
        await e.RespondAsync();

        _sessionCancellation!.Cancel();
    }
}