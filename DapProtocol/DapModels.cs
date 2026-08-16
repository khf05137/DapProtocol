using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DapProtocol;

// -----------------------------------------------------------------------------
// Request arguments
// -----------------------------------------------------------------------------

public sealed class DapEmptyArguments
{
}

public sealed class DapInitializeArguments
{
    public string? ClientId { get; set; }
    public string? ClientName { get; set; }
    public string? AdapterId { get; set; }
    public string? Locale { get; set; }
    public bool? LinesStartAt1 { get; set; }
    public bool? ColumnsStartAt1 { get; set; }
    public string? PathFormat { get; set; }
    public bool? SupportsVariableType { get; set; }
    public bool? SupportsVariablePaging { get; set; }
    public bool? SupportsRunInTerminalRequest { get; set; }
    public bool? SupportsMemoryReferences { get; set; }
    public bool? SupportsProgressReporting { get; set; }
    public bool? SupportsInvalidatedEvent { get; set; }
    public bool? SupportsMemoryEvent { get; set; }
    public bool? SupportsArgsCanBeInterpretedByShell { get; set; }
    public bool? SupportsStartDebuggingRequest { get; set; }
    public bool? SupportsANSIStyling { get; set; }
}

public abstract class DapRestartableRequestArguments
{
    [JsonPropertyName("__restart")]
    public JsonElement? Restart { get; set; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? AdditionalProperties { get; set; }

    public bool TryGetAdditionalProperty(string name, out JsonElement value)
    {
        if (AdditionalProperties is not null &&
            AdditionalProperties.TryGetValue(name, out value))
        {
            return true;
        }

        value = default;
        return false;
    }

    public T? GetAdditionalProperty<T>(string name)
    {
        if (!TryGetAdditionalProperty(name, out var value))
        {
            return default;
        }

        return JsonSerializer.Deserialize<T>(
            value.GetRawText(),
            DapConnection.DefaultSerializerOptions);
    }
}

public sealed class DapLaunchArguments : DapRestartableRequestArguments
{
    public bool? NoDebug { get; set; }
}

public sealed class DapAttachArguments : DapRestartableRequestArguments
{
}

public sealed class DapConfigurationDoneArguments
{
}

public sealed class DapSetBreakpointsArguments
{
    public DapSource Source { get; set; } = new DapSource();
    public DapSourceBreakpoint[]? Breakpoints { get; set; }
    public int[]? Lines { get; set; }
    public bool? SourceModified { get; set; }
}

public sealed class DapSetExceptionBreakpointsArguments
{
    public string[] Filters { get; set; } = Array.Empty<string>();
    public DapExceptionFilterOptions[]? FilterOptions { get; set; }
    public DapExceptionOptions[]? ExceptionOptions { get; set; }
}

public sealed class DapThreadsArguments
{
}

public sealed class DapStackTraceArguments
{
    public int ThreadId { get; set; }
    public int? StartFrame { get; set; }
    public int? Levels { get; set; }
    public DapStackFrameFormat? Format { get; set; }
}

public sealed class DapScopesArguments
{
    public int FrameId { get; set; }
}

public sealed class DapVariablesArguments
{
    public int VariablesReference { get; set; }
    public string? Filter { get; set; }
    public int? Start { get; set; }
    public int? Count { get; set; }
    public DapValueFormat? Format { get; set; }
}

public sealed class DapEvaluateArguments
{
    public string Expression { get; set; } = string.Empty;
    public int? FrameId { get; set; }
    public string? Context { get; set; }
    public DapValueFormat? Format { get; set; }
}

public sealed class DapContinueArguments
{
    public int ThreadId { get; set; }
    public bool? SingleThread { get; set; }
}

public sealed class DapNextArguments
{
    public int ThreadId { get; set; }
    public bool? SingleThread { get; set; }
    public string? Granularity { get; set; }
}

public sealed class DapStepInArguments
{
    public int ThreadId { get; set; }
    public bool? SingleThread { get; set; }
    public int? TargetId { get; set; }
    public string? Granularity { get; set; }
}

public sealed class DapStepOutArguments
{
    public int ThreadId { get; set; }
    public bool? SingleThread { get; set; }
    public string? Granularity { get; set; }
}

public sealed class DapPauseArguments
{
    public int ThreadId { get; set; }
}

public sealed class DapTerminateArguments
{
    public bool? Restart { get; set; }
}

public sealed class DapDisconnectArguments
{
    public bool? Restart { get; set; }
    public bool? TerminateDebuggee { get; set; }
    public bool? SuspendDebuggee { get; set; }
}

public sealed class DapRestartArguments
{
    public JsonElement? Arguments { get; set; }
}

public sealed class DapSourceArguments
{
    public DapSource? Source { get; set; }
    public int SourceReference { get; set; }
}

public sealed class DapExceptionInfoArguments
{
    public int ThreadId { get; set; }
}

public sealed class DapCancelArguments
{
    public int? RequestId { get; set; }
    public string? ProgressId { get; set; }
}

// -----------------------------------------------------------------------------
// Common protocol types
// -----------------------------------------------------------------------------

public sealed class DapSource
{
    public string? Name { get; set; }
    public string? Path { get; set; }
    public int? SourceReference { get; set; }
    public string? PresentationHint { get; set; }
    public string? Origin { get; set; }
    public DapSource[]? Sources { get; set; }
    public object? AdapterData { get; set; }
    public DapChecksum[]? Checksums { get; set; }
}

public sealed class DapChecksum
{
    public string Algorithm { get; set; } = string.Empty;
    public string Checksum { get; set; } = string.Empty;
}

public sealed class DapSourceBreakpoint
{
    public int Line { get; set; }
    public int? Column { get; set; }
    public string? Condition { get; set; }
    public string? HitCondition { get; set; }
    public string? LogMessage { get; set; }
    public string? Mode { get; set; }
}

public sealed class DapExceptionFilterOptions
{
    public string FilterId { get; set; } = string.Empty;
    public string? Condition { get; set; }
    public string? Mode { get; set; }
}

public sealed class DapExceptionOptions
{
    public DapExceptionPathSegment[]? Path { get; set; }
    public string BreakMode { get; set; } = string.Empty;
}

public sealed class DapExceptionPathSegment
{
    public bool? Negate { get; set; }
    public string[] Names { get; set; } = Array.Empty<string>();
}

public sealed class DapStackFrameFormat : DapValueFormat
{
    public bool? Parameters { get; set; }
    public bool? ParameterTypes { get; set; }
    public bool? ParameterNames { get; set; }
    public bool? ParameterValues { get; set; }
    public bool? Line { get; set; }
    public bool? Module { get; set; }
    public bool? IncludeAll { get; set; }
}

public class DapValueFormat
{
    public bool? Hex { get; set; }
}

// -----------------------------------------------------------------------------
// Response body types
// -----------------------------------------------------------------------------

public sealed class DapCapabilities
{
    public bool? SupportsConfigurationDoneRequest { get; set; }
    public bool? SupportsFunctionBreakpoints { get; set; }
    public bool? SupportsConditionalBreakpoints { get; set; }
    public bool? SupportsHitConditionalBreakpoints { get; set; }
    public bool? SupportsEvaluateForHovers { get; set; }
    public bool? SupportsStepBack { get; set; }
    public bool? SupportsSetVariable { get; set; }
    public bool? SupportsRestartFrame { get; set; }
    public bool? SupportsGotoTargetsRequest { get; set; }
    public bool? SupportsStepInTargetsRequest { get; set; }
    public bool? SupportsCompletionsRequest { get; set; }
    public bool? SupportsModulesRequest { get; set; }
    public bool? SupportsRestartRequest { get; set; }
    public bool? SupportsExceptionOptions { get; set; }
    public bool? SupportsValueFormattingOptions { get; set; }
    public bool? SupportsExceptionInfoRequest { get; set; }
    public bool? SupportTerminateDebuggee { get; set; }
    public bool? SupportSuspendDebuggee { get; set; }
    public bool? SupportsDelayedStackTraceLoading { get; set; }
    public bool? SupportsLoadedSourcesRequest { get; set; }
    public bool? SupportsLogPoints { get; set; }
    public bool? SupportsTerminateThreadsRequest { get; set; }
    public bool? SupportsSetExpression { get; set; }
    public bool? SupportsTerminateRequest { get; set; }
    public bool? SupportsDataBreakpoints { get; set; }
    public bool? SupportsReadMemoryRequest { get; set; }
    public bool? SupportsWriteMemoryRequest { get; set; }
    public bool? SupportsDisassembleRequest { get; set; }
    public bool? SupportsCancelRequest { get; set; }
    public bool? SupportsBreakpointLocationsRequest { get; set; }
    public bool? SupportsClipboardContext { get; set; }
    public bool? SupportsSteppingGranularity { get; set; }
    public bool? SupportsInstructionBreakpoints { get; set; }
    public bool? SupportsExceptionFilterOptions { get; set; }
    public bool? SupportsSingleThreadExecutionRequests { get; set; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? AdditionalProperties { get; set; }
}

public sealed class DapSetBreakpointsResponseBody
{
    public DapBreakpoint[] Breakpoints { get; set; } = Array.Empty<DapBreakpoint>();
}

public sealed class DapBreakpoint
{
    public int? Id { get; set; }
    public bool Verified { get; set; }
    public string? Message { get; set; }
    public DapSource? Source { get; set; }
    public int? Line { get; set; }
    public int? Column { get; set; }
    public int? EndLine { get; set; }
    public int? EndColumn { get; set; }
    public string? InstructionReference { get; set; }
    public long? Offset { get; set; }
    public string? Reason { get; set; }
}

public sealed class DapThreadsResponseBody
{
    public DapThread[] Threads { get; set; } = Array.Empty<DapThread>();
}

public sealed class DapThread
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
}

public sealed class DapStackTraceResponseBody
{
    public DapStackFrame[] StackFrames { get; set; } = Array.Empty<DapStackFrame>();
    public int? TotalFrames { get; set; }
}

public sealed class DapStackFrame
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public DapSource? Source { get; set; }
    public int Line { get; set; }
    public int Column { get; set; }
    public int? EndLine { get; set; }
    public int? EndColumn { get; set; }
    public bool? CanRestart { get; set; }
    public string? InstructionPointerReference { get; set; }
    public JsonElement? ModuleId { get; set; }
    public string? PresentationHint { get; set; }
}

public sealed class DapScopesResponseBody
{
    public DapScope[] Scopes { get; set; } = Array.Empty<DapScope>();
}

public sealed class DapScope
{
    public string Name { get; set; } = string.Empty;
    public string? PresentationHint { get; set; }
    public int VariablesReference { get; set; }
    public int? NamedVariables { get; set; }
    public int? IndexedVariables { get; set; }
    public bool Expensive { get; set; }
    public DapSource? Source { get; set; }
    public int? Line { get; set; }
    public int? Column { get; set; }
    public int? EndLine { get; set; }
    public int? EndColumn { get; set; }
}

public sealed class DapVariablesResponseBody
{
    public DapVariable[] Variables { get; set; } = Array.Empty<DapVariable>();
}

public sealed class DapVariable
{
    public string Name { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
    public string? Type { get; set; }
    public string? PresentationHint { get; set; }
    public string? EvaluateName { get; set; }
    public int VariablesReference { get; set; }
    public int? NamedVariables { get; set; }
    public int? IndexedVariables { get; set; }
    public string? MemoryReference { get; set; }
}

public sealed class DapEvaluateResponseBody
{
    public string Result { get; set; } = string.Empty;
    public string? Type { get; set; }
    public string? PresentationHint { get; set; }
    public int VariablesReference { get; set; }
    public int? NamedVariables { get; set; }
    public int? IndexedVariables { get; set; }
    public string? MemoryReference { get; set; }
}

public sealed class DapContinueResponseBody
{
    public bool? AllThreadsContinued { get; set; }
}

public sealed class DapSourceResponseBody
{
    public string Content { get; set; } = string.Empty;
    public string? MimeType { get; set; }
}

public sealed class DapExceptionInfoResponseBody
{
    public string ExceptionId { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string BreakMode { get; set; } = string.Empty;
    public DapExceptionDetails? Details { get; set; }
}

public sealed class DapExceptionDetails
{
    public string? Message { get; set; }
    public string? TypeName { get; set; }
    public string? FullTypeName { get; set; }
    public string? EvaluateName { get; set; }
    public string? StackTrace { get; set; }
    public DapExceptionDetails[]? InnerException { get; set; }
}

// -----------------------------------------------------------------------------
// Event body types
// -----------------------------------------------------------------------------

public enum DapStoppedReason
{
    Step,
    Breakpoint,
    Exception,
    Pause,
    Entry,
    Goto,
    FunctionBreakpoint,
    DataBreakpoint,
    InstructionBreakpoint
}

public enum DapOutputCategory
{
    Console,
    Important,
    Stdout,
    Stderr,
    Telemetry
}

public enum DapBreakpointEventReason
{
    Changed,
    New,
    Removed
}

public enum DapThreadEventReason
{
    Started,
    Exited
}

public sealed class DapStoppedEventBody
{
    public string Reason { get; set; } = string.Empty;
    public string? Description { get; set; }
    public int? ThreadId { get; set; }
    public bool? PreserveFocusHint { get; set; }
    public string? Text { get; set; }
    public bool? AllThreadsStopped { get; set; }
    public int[]? HitBreakpointIds { get; set; }
}

public sealed class DapContinuedEventBody
{
    public int ThreadId { get; set; }
    public bool? AllThreadsContinued { get; set; }
}

public sealed class DapExitedEventBody
{
    public int ExitCode { get; set; }
}

public sealed class DapTerminatedEventBody
{
    public JsonElement? Restart { get; set; }
}

public sealed class DapOutputEventBody
{
    public string? Category { get; set; }
    public string Output { get; set; } = string.Empty;
    public string? Group { get; set; }
    public int? VariablesReference { get; set; }
    public DapSource? Source { get; set; }
    public int? Line { get; set; }
    public int? Column { get; set; }
    public JsonElement? Data { get; set; }
}

public sealed class DapBreakpointEventBody
{
    public string Reason { get; set; } = string.Empty;
    public DapBreakpoint Breakpoint { get; set; } = new DapBreakpoint();
}

public sealed class DapThreadEventBody
{
    public string Reason { get; set; } = string.Empty;
    public int ThreadId { get; set; }
}

public sealed class DapProcessEventBody
{
    public string Name { get; set; } = string.Empty;
    public int? SystemProcessId { get; set; }
    public bool? IsLocalProcess { get; set; }
    public string? StartMethod { get; set; }
    public int? PointerSize { get; set; }
}

// -----------------------------------------------------------------------------
// Reverse request types
// -----------------------------------------------------------------------------

public sealed class DapRunInTerminalRequestArguments
{
    public string Kind { get; set; } = "integrated";
    public string? Title { get; set; }
    public string? Cwd { get; set; }
    public string[] Args { get; set; } = Array.Empty<string>();
    public Dictionary<string, string?>? Env { get; set; }
    public bool? ArgsCanBeInterpretedByShell { get; set; }
}

public sealed class DapStartDebuggingRequestArguments
{
    public Dictionary<string, JsonElement> Configuration { get; set; } =
        new Dictionary<string, JsonElement>();

    public string Request { get; set; } = "launch";
}
