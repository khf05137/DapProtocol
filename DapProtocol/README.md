# DapProtocol

Debug Adapter Protocol (DAP) の通信処理だけを切り出した `netstandard2.0` ライブラリです。

## 方針

- Debuggee / Interpreter / Compiler / Breakpoint判定などは持たない
- DAP framing (`Content-Length`) と JSON serialize / deserialize を担当
- transport は `IDapTransport` でDI
- stdin/stdout と socket は `StreamDapTransport` で共通化
- 標準DAP requestは型付きイベントで通知
- 標準DAP eventは型付きメソッドで送信
- 独自request/eventもサポート
- reverse request (`runInTerminal`, `startDebugging`) のresponse対応付けもサポート
- `netstandard2.0` に存在しない `Stream.ReadExactlyAsync` / `Task.WaitAsync` に依存しない

## 標準入出力

```csharp
var transport = new StreamDapTransport(
    Console.OpenStandardInput(),
    Console.OpenStandardOutput(),
    leaveOpen: true);

using var dap = new DapConnection(transport);

dap.InitializeReceived += OnInitializeAsync;
dap.LaunchReceived += OnLaunchAsync;
dap.SetBreakpointsReceived += OnSetBreakpointsAsync;

await dap.RunAsync(cancellationToken);
```

```csharp
private static async Task OnInitializeAsync(
    object sender,
    DapRequestEventArgs<DapInitializeArguments> e)
{
    var dap = (DapConnection)sender;

    await e.RespondAsync(new DapCapabilities
    {
        SupportsConfigurationDoneRequest = true,
        SupportsTerminateRequest = true,
        SupportsEvaluateForHovers = true
    });

    await dap.SendInitializedEventAsync();
}
```

## Socket

Socket専用のDAP実装は不要です。`NetworkStream` を注入します。

```csharp
var client = new TcpClient();
await client.ConnectAsync(host, port);

var stream = client.GetStream();

var transport = new StreamDapTransport(
    stream,
    stream,
    leaveOpen: false);

using var dap = new DapConnection(transport);
await dap.RunAsync(cancellationToken);
```

## Launchの独自引数

DAPの `launch` / `attach` の引数はデバッグアダプタ固有です。
標準項目以外は `AdditionalProperties` に保持します。

```csharp
dap.LaunchReceived += async (_, e) =>
{
    var program = e.Arguments.GetAdditionalProperty<string>("program");
    var stopOnEntry =
        e.Arguments.GetAdditionalProperty<bool?>("stopOnEntry") ?? false;

    // launch responseをconfigurationDoneまで遅延させたい場合は、
    // eを保持して、このハンドラではRespondAsyncしなくても構いません。
};
```

## カスタムrequest

```csharp
dap.CustomRequestReceived += async (_, e) =>
{
    if (e.Command == "myscript/setMockValue")
    {
        var args = e.DeserializeArguments<MyArguments>();

        // ...
        await e.RespondAsync();
    }
};
```

## カスタムevent

```csharp
await dap.SendCustomEventAsync(
    "myscript/inputRequested",
    new
    {
        function = "READ_DEVICE",
        parameter = "Channel1"
    });
```

## 停止通知

利用側はDAPの文字列リテラルを意識しません。

```csharp
await dap.SendStoppedEventAsync(
    DapStoppedReason.Breakpoint,
    threadId: 1,
    allThreadsStopped: true);

await dap.SendOutputEventAsync(
    "hello\r\n",
    DapOutputCategory.Stdout);
```

## 注意

この初版で型付きイベントとして定義している標準requestは、
既存のMyScript DebugAdapterで使用していた要求を中心に、
`attach`, `restart`, `source`, `exceptionInfo`, `cancel` を加えた範囲です。

それ以外のrequestは `CustomRequestReceived` にフォールバックします。
DAPの標準requestを追加する場合も、`DapProtocolNames`、
対応するArguments型、イベント、`DispatchRequestAsync` のcaseを追加するだけです。
