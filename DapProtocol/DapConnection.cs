using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace DapProtocol;

/// <summary>
/// Debug Adapter Protocolの型付き通信ラッパーです。
/// Debuggee、Interpreter、Breakpoint判定などのデバッグ実装は扱いません。
/// </summary>
public sealed class DapConnection : IDisposable
{
    private const int DefaultMaxHeaderLineLength = 8192;
    private const int DefaultMaxContentLength = 16 * 1024 * 1024;

    private readonly IDapTransport _transport;
    private readonly JsonSerializerOptions _serializerOptions;
    private readonly SemaphoreSlim _writeLock = new SemaphoreSlim(1, 1);
    private readonly CancellationTokenSource _disposeCancellation =
        new CancellationTokenSource();
    private readonly ConcurrentDictionary<int, TaskCompletionSource<DapResponseMessage>>
        _pendingRequests =
            new ConcurrentDictionary<int, TaskCompletionSource<DapResponseMessage>>();

    private int _sequence;
    private int _running;
    private bool _disposed;

    public DapConnection(
        IDapTransport transport,
        JsonSerializerOptions? serializerOptions = null)
    {
        _transport = transport ?? throw new ArgumentNullException(nameof(transport));
        _serializerOptions = serializerOptions is null
            ? CreateDefaultSerializerOptions()
            : new JsonSerializerOptions(serializerOptions);
    }

    /// <summary>
    /// JsonElementから利用側が追加データをデシリアライズする際の既定設定です。
    /// </summary>
    public static JsonSerializerOptions DefaultSerializerOptions { get; } =
        CreateDefaultSerializerOptions();

    internal JsonSerializerOptions SerializerOptions => _serializerOptions;

    // -------------------------------------------------------------------------
    // Typed request events
    // -------------------------------------------------------------------------

    public event DapRequestReceivedEventHandler<DapInitializeArguments>?
        InitializeReceived;

    public event DapRequestReceivedEventHandler<DapLaunchArguments>?
        LaunchReceived;

    public event DapRequestReceivedEventHandler<DapAttachArguments>?
        AttachReceived;

    public event DapRequestReceivedEventHandler<DapConfigurationDoneArguments>?
        ConfigurationDoneReceived;

    public event DapRequestReceivedEventHandler<DapSetBreakpointsArguments>?
        SetBreakpointsReceived;

    public event DapRequestReceivedEventHandler<DapSetExceptionBreakpointsArguments>?
        SetExceptionBreakpointsReceived;

    public event DapRequestReceivedEventHandler<DapThreadsArguments>?
        ThreadsReceived;

    public event DapRequestReceivedEventHandler<DapStackTraceArguments>?
        StackTraceReceived;

    public event DapRequestReceivedEventHandler<DapScopesArguments>?
        ScopesReceived;

    public event DapRequestReceivedEventHandler<DapVariablesArguments>?
        VariablesReceived;

    public event DapRequestReceivedEventHandler<DapEvaluateArguments>?
        EvaluateReceived;

    public event DapRequestReceivedEventHandler<DapContinueArguments>?
        ContinueReceived;

    public event DapRequestReceivedEventHandler<DapNextArguments>?
        NextReceived;

    public event DapRequestReceivedEventHandler<DapStepInArguments>?
        StepInReceived;

    public event DapRequestReceivedEventHandler<DapStepOutArguments>?
        StepOutReceived;

    public event DapRequestReceivedEventHandler<DapPauseArguments>?
        PauseReceived;

    public event DapRequestReceivedEventHandler<DapTerminateArguments>?
        TerminateReceived;

    public event DapRequestReceivedEventHandler<DapDisconnectArguments>?
        DisconnectReceived;

    public event DapRequestReceivedEventHandler<DapRestartArguments>?
        RestartReceived;

    public event DapRequestReceivedEventHandler<DapSourceArguments>?
        SourceReceived;

    public event DapRequestReceivedEventHandler<DapExceptionInfoArguments>?
        ExceptionInfoReceived;

    public event DapRequestReceivedEventHandler<DapCancelArguments>?
        CancelReceived;

    /// <summary>
    /// このライブラリが型付きイベントとして定義していないrequestを通知します。
    /// 独自DAP requestの受信にも使用します。
    /// </summary>
    public event DapCustomRequestReceivedEventHandler? CustomRequestReceived;

    /// <summary>
    /// 相手側からeventが届いた場合に通知します。
    /// Debug Adapterとして使う通常ケースでは主に送信側ですが、
    /// 双方向利用や独自eventの受信にも対応できます。
    /// </summary>
    public event DapEventReceivedEventHandler? EventReceived;

    public event EventHandler<DapHandlerExceptionEventArgs>? HandlerException;

    public event EventHandler? ConnectionClosed;

    // -------------------------------------------------------------------------
    // Receive loop
    // -------------------------------------------------------------------------

    public async Task RunAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();

        if (Interlocked.Exchange(ref _running, 1) != 0)
        {
            throw new InvalidOperationException("DapConnection.RunAsyncは同時に複数実行できません。");
        }

        using (var linkedCancellation =
               CancellationTokenSource.CreateLinkedTokenSource(
                   cancellationToken,
                   _disposeCancellation.Token))
        {
            try
            {
                while (!linkedCancellation.IsCancellationRequested)
                {
                    var payload = await ReadMessageAsync(linkedCancellation.Token)
                        .ConfigureAwait(false);

                    if (payload is null)
                    {
                        return;
                    }

                    using (var document = JsonDocument.Parse(payload))
                    {
                        var root = document.RootElement;

                        if (!root.TryGetProperty("type", out var typeElement))
                        {
                            throw new InvalidDataException("DAP messageにtypeがありません。");
                        }

                        var messageType = typeElement.GetString();

                        switch (messageType)
                        {
                            case DapProtocolNames.RequestType:
                                await DispatchRequestAsync(
                                        root,
                                        linkedCancellation.Token)
                                    .ConfigureAwait(false);
                                break;

                            case DapProtocolNames.ResponseType:
                                HandleResponse(root);
                                break;

                            case DapProtocolNames.EventType:
                                await HandleIncomingEventAsync(root)
                                    .ConfigureAwait(false);
                                break;

                            default:
                                throw new InvalidDataException(
                                    $"未知のDAP message typeです: {messageType}");
                        }
                    }
                }
            }
            finally
            {
                Interlocked.Exchange(ref _running, 0);
                FailPendingRequests(
                    new EndOfStreamException("DAP connectionが終了しました。"));
                ConnectionClosed?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    // -------------------------------------------------------------------------
    // Response
    // -------------------------------------------------------------------------

    internal Task SendResponseAsync(
        int requestSequence,
        string command,
        object? body,
        CancellationToken cancellationToken)
    {
        return WriteMessageAsync(
            sequence => new
            {
                seq = sequence,
                type = DapProtocolNames.ResponseType,
                request_seq = requestSequence,
                success = true,
                command,
                body
            },
            cancellationToken);
    }

    internal Task SendErrorResponseAsync(
        int requestSequence,
        string command,
        string message,
        object? body,
        CancellationToken cancellationToken)
    {
        return WriteMessageAsync(
            sequence => new
            {
                seq = sequence,
                type = DapProtocolNames.ResponseType,
                request_seq = requestSequence,
                success = false,
                command,
                message,
                body
            },
            cancellationToken);
    }

    // -------------------------------------------------------------------------
    // Standard events
    // -------------------------------------------------------------------------

    public Task SendInitializedEventAsync(
        CancellationToken cancellationToken = default)
    {
        return SendEventCoreAsync(
            DapProtocolNames.InitializedEvent,
            null,
            cancellationToken);
    }

    public Task SendStoppedEventAsync(
        DapStoppedReason reason,
        int? threadId = null,
        bool? allThreadsStopped = null,
        string? description = null,
        string? text = null,
        bool? preserveFocusHint = null,
        int[]? hitBreakpointIds = null,
        CancellationToken cancellationToken = default)
    {
        var body = new DapStoppedEventBody
        {
            Reason = ToProtocolValue(reason),
            ThreadId = threadId,
            AllThreadsStopped = allThreadsStopped,
            Description = description,
            Text = text,
            PreserveFocusHint = preserveFocusHint,
            HitBreakpointIds = hitBreakpointIds
        };

        return SendEventCoreAsync(
            DapProtocolNames.StoppedEvent,
            body,
            cancellationToken);
    }

    /// <summary>
    /// DAPで将来追加されたreasonや実装固有reasonを送るためのescape hatchです。
    /// 通常はDapStoppedReason版を使用してください。
    /// </summary>
    public Task SendStoppedEventAsync(
        string reason,
        int? threadId = null,
        bool? allThreadsStopped = null,
        string? description = null,
        string? text = null,
        bool? preserveFocusHint = null,
        int[]? hitBreakpointIds = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(reason))
        {
            throw new ArgumentException("reasonを指定してください。", nameof(reason));
        }

        return SendEventCoreAsync(
            DapProtocolNames.StoppedEvent,
            new DapStoppedEventBody
            {
                Reason = reason,
                ThreadId = threadId,
                AllThreadsStopped = allThreadsStopped,
                Description = description,
                Text = text,
                PreserveFocusHint = preserveFocusHint,
                HitBreakpointIds = hitBreakpointIds
            },
            cancellationToken);
    }

    public Task SendContinuedEventAsync(
        int threadId,
        bool? allThreadsContinued = null,
        CancellationToken cancellationToken = default)
    {
        return SendEventCoreAsync(
            DapProtocolNames.ContinuedEvent,
            new DapContinuedEventBody
            {
                ThreadId = threadId,
                AllThreadsContinued = allThreadsContinued
            },
            cancellationToken);
    }

    public Task SendExitedEventAsync(
        int exitCode,
        CancellationToken cancellationToken = default)
    {
        return SendEventCoreAsync(
            DapProtocolNames.ExitedEvent,
            new DapExitedEventBody { ExitCode = exitCode },
            cancellationToken);
    }

    public Task SendTerminatedEventAsync(
        JsonElement? restart = null,
        CancellationToken cancellationToken = default)
    {
        object? body = restart.HasValue
            ? new DapTerminatedEventBody { Restart = restart }
            : null;

        return SendEventCoreAsync(
            DapProtocolNames.TerminatedEvent,
            body,
            cancellationToken);
    }

    public Task SendOutputEventAsync(
        string output,
        DapOutputCategory category,
        DapSource? source = null,
        int? line = null,
        int? column = null,
        CancellationToken cancellationToken = default)
    {
        return SendOutputEventAsync(
            output,
            ToProtocolValue(category),
            source,
            line,
            column,
            cancellationToken);
    }

    public Task SendOutputEventAsync(
        string output,
        string? category = null,
        DapSource? source = null,
        int? line = null,
        int? column = null,
        CancellationToken cancellationToken = default)
    {
        if (output is null)
        {
            throw new ArgumentNullException(nameof(output));
        }

        return SendEventCoreAsync(
            DapProtocolNames.OutputEvent,
            new DapOutputEventBody
            {
                Category = category,
                Output = output,
                Source = source,
                Line = line,
                Column = column
            },
            cancellationToken);
    }

    public Task SendBreakpointEventAsync(
        DapBreakpointEventReason reason,
        DapBreakpoint breakpoint,
        CancellationToken cancellationToken = default)
    {
        return SendBreakpointEventAsync(
            ToProtocolValue(reason),
            breakpoint,
            cancellationToken);
    }

    public Task SendBreakpointEventAsync(
        string reason,
        DapBreakpoint breakpoint,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(reason))
        {
            throw new ArgumentException("reasonを指定してください。", nameof(reason));
        }

        if (breakpoint is null)
        {
            throw new ArgumentNullException(nameof(breakpoint));
        }

        return SendEventCoreAsync(
            DapProtocolNames.BreakpointEvent,
            new DapBreakpointEventBody
            {
                Reason = reason,
                Breakpoint = breakpoint
            },
            cancellationToken);
    }

    public Task SendThreadEventAsync(
        DapThreadEventReason reason,
        int threadId,
        CancellationToken cancellationToken = default)
    {
        return SendThreadEventAsync(
            ToProtocolValue(reason),
            threadId,
            cancellationToken);
    }

    public Task SendThreadEventAsync(
        string reason,
        int threadId,
        CancellationToken cancellationToken = default)
    {
        return SendEventCoreAsync(
            DapProtocolNames.ThreadEvent,
            new DapThreadEventBody
            {
                Reason = reason,
                ThreadId = threadId
            },
            cancellationToken);
    }

    public Task SendProcessEventAsync(
        DapProcessEventBody body,
        CancellationToken cancellationToken = default)
    {
        if (body is null)
        {
            throw new ArgumentNullException(nameof(body));
        }

        return SendEventCoreAsync(
            DapProtocolNames.ProcessEvent,
            body,
            cancellationToken);
    }

    /// <summary>
    /// DAP標準外の独自eventを送信します。
    /// </summary>
    public Task SendCustomEventAsync(
        string eventName,
        object? body = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(eventName))
        {
            throw new ArgumentException(
                "eventNameを指定してください。",
                nameof(eventName));
        }

        return SendEventCoreAsync(eventName, body, cancellationToken);
    }

    // -------------------------------------------------------------------------
    // Reverse/custom requests
    // -------------------------------------------------------------------------

    public Task<DapResponseMessage> SendRunInTerminalRequestAsync(
        DapRunInTerminalRequestArguments arguments,
        CancellationToken cancellationToken = default)
    {
        if (arguments is null)
        {
            throw new ArgumentNullException(nameof(arguments));
        }

        return SendRequestCoreAsync(
            DapProtocolNames.RunInTerminalCommand,
            arguments,
            cancellationToken);
    }

    public Task<DapResponseMessage> SendStartDebuggingRequestAsync(
        DapStartDebuggingRequestArguments arguments,
        CancellationToken cancellationToken = default)
    {
        if (arguments is null)
        {
            throw new ArgumentNullException(nameof(arguments));
        }

        return SendRequestCoreAsync(
            DapProtocolNames.StartDebuggingCommand,
            arguments,
            cancellationToken);
    }

    /// <summary>
    /// DAP標準外の独自requestを送信します。
    /// responseはrequest_seqで自動的に対応付けられます。
    /// </summary>
    public Task<DapResponseMessage> SendCustomRequestAsync(
        string command,
        object? arguments = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(command))
        {
            throw new ArgumentException(
                "commandを指定してください。",
                nameof(command));
        }

        return SendRequestCoreAsync(command, arguments, cancellationToken);
    }

    // -------------------------------------------------------------------------
    // Dispatch
    // -------------------------------------------------------------------------

    private async Task DispatchRequestAsync(
        JsonElement request,
        CancellationToken cancellationToken)
    {
        var sequence = GetRequiredInt32(request, "seq");
        var command = GetRequiredString(request, "command");

        switch (command)
        {
            case DapProtocolNames.InitializeCommand:
                await DispatchTypedAsync(
                    sequence,
                    command,
                    request,
                    InitializeReceived,
                    cancellationToken).ConfigureAwait(false);
                break;

            case DapProtocolNames.LaunchCommand:
                await DispatchTypedAsync(
                    sequence,
                    command,
                    request,
                    LaunchReceived,
                    cancellationToken).ConfigureAwait(false);
                break;

            case DapProtocolNames.AttachCommand:
                await DispatchTypedAsync(
                    sequence,
                    command,
                    request,
                    AttachReceived,
                    cancellationToken).ConfigureAwait(false);
                break;

            case DapProtocolNames.ConfigurationDoneCommand:
                await DispatchTypedAsync(
                    sequence,
                    command,
                    request,
                    ConfigurationDoneReceived,
                    cancellationToken).ConfigureAwait(false);
                break;

            case DapProtocolNames.SetBreakpointsCommand:
                await DispatchTypedAsync(
                    sequence,
                    command,
                    request,
                    SetBreakpointsReceived,
                    cancellationToken).ConfigureAwait(false);
                break;

            case DapProtocolNames.SetExceptionBreakpointsCommand:
                await DispatchTypedAsync(
                    sequence,
                    command,
                    request,
                    SetExceptionBreakpointsReceived,
                    cancellationToken).ConfigureAwait(false);
                break;

            case DapProtocolNames.ThreadsCommand:
                await DispatchTypedAsync(
                    sequence,
                    command,
                    request,
                    ThreadsReceived,
                    cancellationToken).ConfigureAwait(false);
                break;

            case DapProtocolNames.StackTraceCommand:
                await DispatchTypedAsync(
                    sequence,
                    command,
                    request,
                    StackTraceReceived,
                    cancellationToken).ConfigureAwait(false);
                break;

            case DapProtocolNames.ScopesCommand:
                await DispatchTypedAsync(
                    sequence,
                    command,
                    request,
                    ScopesReceived,
                    cancellationToken).ConfigureAwait(false);
                break;

            case DapProtocolNames.VariablesCommand:
                await DispatchTypedAsync(
                    sequence,
                    command,
                    request,
                    VariablesReceived,
                    cancellationToken).ConfigureAwait(false);
                break;

            case DapProtocolNames.EvaluateCommand:
                await DispatchTypedAsync(
                    sequence,
                    command,
                    request,
                    EvaluateReceived,
                    cancellationToken).ConfigureAwait(false);
                break;

            case DapProtocolNames.ContinueCommand:
                await DispatchTypedAsync(
                    sequence,
                    command,
                    request,
                    ContinueReceived,
                    cancellationToken).ConfigureAwait(false);
                break;

            case DapProtocolNames.NextCommand:
                await DispatchTypedAsync(
                    sequence,
                    command,
                    request,
                    NextReceived,
                    cancellationToken).ConfigureAwait(false);
                break;

            case DapProtocolNames.StepInCommand:
                await DispatchTypedAsync(
                    sequence,
                    command,
                    request,
                    StepInReceived,
                    cancellationToken).ConfigureAwait(false);
                break;

            case DapProtocolNames.StepOutCommand:
                await DispatchTypedAsync(
                    sequence,
                    command,
                    request,
                    StepOutReceived,
                    cancellationToken).ConfigureAwait(false);
                break;

            case DapProtocolNames.PauseCommand:
                await DispatchTypedAsync(
                    sequence,
                    command,
                    request,
                    PauseReceived,
                    cancellationToken).ConfigureAwait(false);
                break;

            case DapProtocolNames.TerminateCommand:
                await DispatchTypedAsync(
                    sequence,
                    command,
                    request,
                    TerminateReceived,
                    cancellationToken).ConfigureAwait(false);
                break;

            case DapProtocolNames.DisconnectCommand:
                await DispatchTypedAsync(
                    sequence,
                    command,
                    request,
                    DisconnectReceived,
                    cancellationToken).ConfigureAwait(false);
                break;

            case DapProtocolNames.RestartCommand:
                await DispatchTypedAsync(
                    sequence,
                    command,
                    request,
                    RestartReceived,
                    cancellationToken).ConfigureAwait(false);
                break;

            case DapProtocolNames.SourceCommand:
                await DispatchTypedAsync(
                    sequence,
                    command,
                    request,
                    SourceReceived,
                    cancellationToken).ConfigureAwait(false);
                break;

            case DapProtocolNames.ExceptionInfoCommand:
                await DispatchTypedAsync(
                    sequence,
                    command,
                    request,
                    ExceptionInfoReceived,
                    cancellationToken).ConfigureAwait(false);
                break;

            case DapProtocolNames.CancelCommand:
                await DispatchTypedAsync(
                    sequence,
                    command,
                    request,
                    CancelReceived,
                    cancellationToken).ConfigureAwait(false);
                break;

            default:
                await DispatchCustomRequestAsync(
                    sequence,
                    command,
                    request,
                    cancellationToken).ConfigureAwait(false);
                break;
        }
    }

    private async Task DispatchTypedAsync<TArguments>(
        int sequence,
        string command,
        JsonElement request,
        DapRequestReceivedEventHandler<TArguments>? handler,
        CancellationToken cancellationToken)
        where TArguments : class, new()
    {
        if (handler is null)
        {
            await SendUnsupportedRequestAsync(
                sequence,
                command,
                cancellationToken).ConfigureAwait(false);
            return;
        }

        TArguments arguments;
        try
        {
            arguments = DeserializeArguments<TArguments>(request);
        }
        catch (Exception exception)
        {
            await SendErrorResponseAsync(
                sequence,
                command,
                $"DAP request argumentsの解析に失敗しました: {exception.Message}",
                null,
                cancellationToken).ConfigureAwait(false);
            return;
        }

        var eventArgs =
            new DapRequestEventArgs<TArguments>(
                this,
                sequence,
                command,
                arguments);

        await InvokeRequestHandlersAsync(
            handler,
            eventArgs,
            cancellationToken).ConfigureAwait(false);
    }

    private async Task DispatchCustomRequestAsync(
        int sequence,
        string command,
        JsonElement request,
        CancellationToken cancellationToken)
    {
        var handler = CustomRequestReceived;
        if (handler is null)
        {
            await SendUnsupportedRequestAsync(
                sequence,
                command,
                cancellationToken).ConfigureAwait(false);
            return;
        }

        JsonElement? arguments = null;
        if (request.TryGetProperty("arguments", out var argumentsElement))
        {
            arguments = argumentsElement.Clone();
        }

        var eventArgs =
            new DapCustomRequestEventArgs(
                this,
                sequence,
                command,
                arguments);

        foreach (var item in handler.GetInvocationList()
                                   .Cast<DapCustomRequestReceivedEventHandler>())
        {
            try
            {
                await item(this, eventArgs).ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                HandlerException?.Invoke(
                    this,
                    new DapHandlerExceptionEventArgs(command, exception));

                if (!eventArgs.HasResponded)
                {
                    await eventArgs.RespondErrorAsync(
                        exception.Message,
                        cancellationToken: cancellationToken)
                        .ConfigureAwait(false);
                }

                return;
            }
        }
    }

    private async Task InvokeRequestHandlersAsync<TArguments>(
        DapRequestReceivedEventHandler<TArguments> handler,
        DapRequestEventArgs<TArguments> eventArgs,
        CancellationToken cancellationToken)
    {
        foreach (var item in handler.GetInvocationList()
                                   .Cast<DapRequestReceivedEventHandler<TArguments>>())
        {
            try
            {
                await item(this, eventArgs).ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                HandlerException?.Invoke(
                    this,
                    new DapHandlerExceptionEventArgs(
                        eventArgs.Command,
                        exception));

                if (!eventArgs.HasResponded)
                {
                    await eventArgs.RespondErrorAsync(
                        exception.Message,
                        cancellationToken: cancellationToken)
                        .ConfigureAwait(false);
                }

                return;
            }
        }
    }

    private async Task HandleIncomingEventAsync(JsonElement root)
    {
        var handler = EventReceived;
        if (handler is null)
        {
            return;
        }

        var sequence = GetRequiredInt32(root, "seq");
        var eventName = GetRequiredString(root, "event");

        JsonElement? body = null;
        if (root.TryGetProperty("body", out var bodyElement))
        {
            body = bodyElement.Clone();
        }

        var eventArgs =
            new DapIncomingEventEventArgs(sequence, eventName, body);

        foreach (var item in handler.GetInvocationList()
                                   .Cast<DapEventReceivedEventHandler>())
        {
            try
            {
                await item(this, eventArgs).ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                HandlerException?.Invoke(
                    this,
                    new DapHandlerExceptionEventArgs(
                        eventName,
                        exception));
            }
        }
    }

    private void HandleResponse(JsonElement root)
    {
        var sequence = GetRequiredInt32(root, "seq");
        var requestSequence = GetRequiredInt32(root, "request_seq");
        var success = root.GetProperty("success").GetBoolean();
        var command = GetRequiredString(root, "command");

        string? message = null;
        if (root.TryGetProperty("message", out var messageElement) &&
            messageElement.ValueKind == JsonValueKind.String)
        {
            message = messageElement.GetString();
        }

        JsonElement? body = null;
        if (root.TryGetProperty("body", out var bodyElement))
        {
            body = bodyElement.Clone();
        }

        if (_pendingRequests.TryRemove(
            requestSequence,
            out var completion))
        {
            completion.TrySetResult(
                new DapResponseMessage(
                    sequence,
                    requestSequence,
                    success,
                    command,
                    message,
                    body));
        }
    }

    // -------------------------------------------------------------------------
    // Outgoing request internals
    // -------------------------------------------------------------------------

    private async Task<DapResponseMessage> SendRequestCoreAsync(
        string command,
        object? arguments,
        CancellationToken cancellationToken)
    {
        ThrowIfDisposed();

        TaskCompletionSource<DapResponseMessage>? completion = null;
        CancellationTokenRegistration cancellationRegistration = default;
        var requestSequence = 0;

        // seqの採番と実際の書き込み順序を同じロックで保護する。
        // DAPでは各送信側のseqは送信順に単調増加する。
        await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            requestSequence = Interlocked.Increment(ref _sequence);

            completion =
                new TaskCompletionSource<DapResponseMessage>(
                    TaskCreationOptions.RunContinuationsAsynchronously);

            if (!_pendingRequests.TryAdd(requestSequence, completion))
            {
                throw new InvalidOperationException(
                    $"重複したDAP request seqです: {requestSequence}");
            }

            if (cancellationToken.CanBeCanceled)
            {
                cancellationRegistration = cancellationToken.Register(
                    () =>
                    {
                        if (_pendingRequests.TryRemove(
                            requestSequence,
                            out var pending))
                        {
                            pending.TrySetCanceled();
                        }
                    });
            }

            await WritePayloadAsync(
                new
                {
                    seq = requestSequence,
                    type = DapProtocolNames.RequestType,
                    command,
                    arguments
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            if (requestSequence != 0)
            {
                _pendingRequests.TryRemove(requestSequence, out _);
            }

            cancellationRegistration.Dispose();
            throw;
        }
        finally
        {
            _writeLock.Release();
        }

        try
        {
            return await completion!.Task.ConfigureAwait(false);
        }
        finally
        {
            cancellationRegistration.Dispose();
        }
    }

    // -------------------------------------------------------------------------
    // Framing / serialization
    // -------------------------------------------------------------------------

    private Task SendEventCoreAsync(
        string eventName,
        object? body,
        CancellationToken cancellationToken)
    {
        return WriteMessageAsync(
            sequence => new
            {
                seq = sequence,
                type = DapProtocolNames.EventType,
                @event = eventName,
                body
            },
            cancellationToken);
    }

    private async Task WriteMessageAsync(
        Func<int, object> createMessage,
        CancellationToken cancellationToken)
    {
        ThrowIfDisposed();

        await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var sequence = Interlocked.Increment(ref _sequence);
            var message = createMessage(sequence);
            await WritePayloadAsync(message, cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    private async Task WritePayloadAsync(
        object message,
        CancellationToken cancellationToken)
    {
        var payload =
            JsonSerializer.SerializeToUtf8Bytes(
                message,
                _serializerOptions);

        var header =
            Encoding.ASCII.GetBytes(
                $"Content-Length: {payload.Length}\r\n\r\n");

        await _transport.WriteAsync(
            header,
            0,
            header.Length,
            cancellationToken).ConfigureAwait(false);

        await _transport.WriteAsync(
            payload,
            0,
            payload.Length,
            cancellationToken).ConfigureAwait(false);

        await _transport.FlushAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task<byte[]?> ReadMessageAsync(
        CancellationToken cancellationToken)
    {
        var contentLength = -1;

        while (true)
        {
            var line = await ReadHeaderLineAsync(cancellationToken)
                .ConfigureAwait(false);

            if (line is null)
            {
                return null;
            }

            if (line.Length == 0)
            {
                break;
            }

            if (line.StartsWith(
                    "Content-Length:",
                    StringComparison.OrdinalIgnoreCase) &&
                int.TryParse(
                    line.Substring("Content-Length:".Length).Trim(),
                    out var parsedLength))
            {
                contentLength = parsedLength;
            }
        }

        if (contentLength < 0)
        {
            throw new InvalidDataException(
                "DAP messageにContent-Lengthヘッダーがありません。");
        }

        if (contentLength > DefaultMaxContentLength)
        {
            throw new InvalidDataException(
                $"DAP messageが大きすぎます: {contentLength} bytes");
        }

        var payload = new byte[contentLength];
        await ReadExactlyAsync(
            payload,
            0,
            payload.Length,
            cancellationToken).ConfigureAwait(false);

        return payload;
    }

    private async Task<string?> ReadHeaderLineAsync(
        CancellationToken cancellationToken)
    {
        var bytes = new List<byte>();
        var buffer = new byte[1];

        while (true)
        {
            var read = await _transport.ReadAsync(
                buffer,
                0,
                1,
                cancellationToken).ConfigureAwait(false);

            if (read == 0)
            {
                return bytes.Count == 0
                    ? null
                    : Encoding.ASCII.GetString(bytes.ToArray());
            }

            if (buffer[0] == (byte)'\n')
            {
                if (bytes.Count > 0 &&
                    bytes[bytes.Count - 1] == (byte)'\r')
                {
                    bytes.RemoveAt(bytes.Count - 1);
                }

                return Encoding.ASCII.GetString(bytes.ToArray());
            }

            bytes.Add(buffer[0]);

            if (bytes.Count > DefaultMaxHeaderLineLength)
            {
                throw new InvalidDataException(
                    "DAP header lineが長すぎます。");
            }
        }
    }

    private async Task ReadExactlyAsync(
        byte[] buffer,
        int offset,
        int count,
        CancellationToken cancellationToken)
    {
        var readTotal = 0;

        while (readTotal < count)
        {
            var read = await _transport.ReadAsync(
                buffer,
                offset + readTotal,
                count - readTotal,
                cancellationToken).ConfigureAwait(false);

            if (read == 0)
            {
                throw new EndOfStreamException(
                    "DAP messageの途中でstreamが終了しました。");
            }

            readTotal += read;
        }
    }

    // -------------------------------------------------------------------------
    // Helpers
    // -------------------------------------------------------------------------

    private TArguments DeserializeArguments<TArguments>(JsonElement request)
        where TArguments : class, new()
    {
        if (!request.TryGetProperty(
            "arguments",
            out var argumentsElement) ||
            argumentsElement.ValueKind == JsonValueKind.Null)
        {
            return new TArguments();
        }

        return JsonSerializer.Deserialize<TArguments>(
                   argumentsElement.GetRawText(),
                   _serializerOptions)
               ?? new TArguments();
    }

    private Task SendUnsupportedRequestAsync(
        int sequence,
        string command,
        CancellationToken cancellationToken)
    {
        return SendErrorResponseAsync(
            sequence,
            command,
            $"未対応のDAP requestです: {command}",
            null,
            cancellationToken);
    }

    private void FailPendingRequests(Exception exception)
    {
        foreach (var pair in _pendingRequests.ToArray())
        {
            if (_pendingRequests.TryRemove(pair.Key, out var completion))
            {
                completion.TrySetException(exception);
            }
        }
    }

    private static int GetRequiredInt32(
        JsonElement element,
        string propertyName)
    {
        if (!element.TryGetProperty(
                propertyName,
                out var property))
        {
            throw new InvalidDataException(
                $"DAP messageに{propertyName}がありません。");
        }

        return property.GetInt32();
    }

    private static string GetRequiredString(
        JsonElement element,
        string propertyName)
    {
        if (!element.TryGetProperty(
                propertyName,
                out var property))
        {
            throw new InvalidDataException(
                $"DAP messageに{propertyName}がありません。");
        }

        return property.GetString()
               ?? throw new InvalidDataException(
                   $"DAP messageの{propertyName}がnullです。");
    }

    private static string ToProtocolValue(DapStoppedReason reason)
    {
        switch (reason)
        {
            case DapStoppedReason.Step:
                return "step";
            case DapStoppedReason.Breakpoint:
                return "breakpoint";
            case DapStoppedReason.Exception:
                return "exception";
            case DapStoppedReason.Pause:
                return "pause";
            case DapStoppedReason.Entry:
                return "entry";
            case DapStoppedReason.Goto:
                return "goto";
            case DapStoppedReason.FunctionBreakpoint:
                return "function breakpoint";
            case DapStoppedReason.DataBreakpoint:
                return "data breakpoint";
            case DapStoppedReason.InstructionBreakpoint:
                return "instruction breakpoint";
            default:
                throw new ArgumentOutOfRangeException(
                    nameof(reason),
                    reason,
                    null);
        }
    }

    private static string ToProtocolValue(DapOutputCategory category)
    {
        switch (category)
        {
            case DapOutputCategory.Console:
                return "console";
            case DapOutputCategory.Important:
                return "important";
            case DapOutputCategory.Stdout:
                return "stdout";
            case DapOutputCategory.Stderr:
                return "stderr";
            case DapOutputCategory.Telemetry:
                return "telemetry";
            default:
                throw new ArgumentOutOfRangeException(
                    nameof(category),
                    category,
                    null);
        }
    }

    private static string ToProtocolValue(DapBreakpointEventReason reason)
    {
        switch (reason)
        {
            case DapBreakpointEventReason.Changed:
                return "changed";
            case DapBreakpointEventReason.New:
                return "new";
            case DapBreakpointEventReason.Removed:
                return "removed";
            default:
                throw new ArgumentOutOfRangeException(
                    nameof(reason),
                    reason,
                    null);
        }
    }

    private static string ToProtocolValue(DapThreadEventReason reason)
    {
        switch (reason)
        {
            case DapThreadEventReason.Started:
                return "started";
            case DapThreadEventReason.Exited:
                return "exited";
            default:
                throw new ArgumentOutOfRangeException(
                    nameof(reason),
                    reason,
                    null);
        }
    }

    private static JsonSerializerOptions CreateDefaultSerializerOptions()
    {
        return new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        };
    }

    private void ThrowIfDisposed()
    {
        if (_disposed)
        {
            throw new ObjectDisposedException(nameof(DapConnection));
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _disposeCancellation.Cancel();
        FailPendingRequests(
            new ObjectDisposedException(nameof(DapConnection)));

        _transport.Dispose();
        _writeLock.Dispose();
        _disposeCancellation.Dispose();
    }
}

internal static class DapProtocolNames
{
    public const string RequestType = "request";
    public const string ResponseType = "response";
    public const string EventType = "event";

    public const string InitializeCommand = "initialize";
    public const string LaunchCommand = "launch";
    public const string AttachCommand = "attach";
    public const string ConfigurationDoneCommand = "configurationDone";
    public const string SetBreakpointsCommand = "setBreakpoints";
    public const string SetExceptionBreakpointsCommand = "setExceptionBreakpoints";
    public const string ThreadsCommand = "threads";
    public const string StackTraceCommand = "stackTrace";
    public const string ScopesCommand = "scopes";
    public const string VariablesCommand = "variables";
    public const string EvaluateCommand = "evaluate";
    public const string ContinueCommand = "continue";
    public const string NextCommand = "next";
    public const string StepInCommand = "stepIn";
    public const string StepOutCommand = "stepOut";
    public const string PauseCommand = "pause";
    public const string TerminateCommand = "terminate";
    public const string DisconnectCommand = "disconnect";
    public const string RestartCommand = "restart";
    public const string SourceCommand = "source";
    public const string ExceptionInfoCommand = "exceptionInfo";
    public const string CancelCommand = "cancel";

    public const string RunInTerminalCommand = "runInTerminal";
    public const string StartDebuggingCommand = "startDebugging";

    public const string InitializedEvent = "initialized";
    public const string StoppedEvent = "stopped";
    public const string ContinuedEvent = "continued";
    public const string ExitedEvent = "exited";
    public const string TerminatedEvent = "terminated";
    public const string OutputEvent = "output";
    public const string BreakpointEvent = "breakpoint";
    public const string ThreadEvent = "thread";
    public const string ProcessEvent = "process";
}
