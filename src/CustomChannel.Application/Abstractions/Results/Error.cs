namespace CustomChannel.Application.Abstractions.Results;

public enum ErrorType
{
    /// <summary>An expected business failure.</summary>
    Failure,

    /// <summary>The request conflicts with the current state (e.g. the campaign is already finished).</summary>
    Conflict,

    /// <summary>An unexpected infrastructure failure (exception). Logged where it is caught.</summary>
    Unexpected,
}

public sealed record Error(string Code, string Message, ErrorType Type)
{
    public static Error Failure(string code, string message) => new(code, message, ErrorType.Failure);

    public static Error Conflict(string code, string message) => new(code, message, ErrorType.Conflict);

    public static Error Unexpected(string code, string message) => new(code, message, ErrorType.Unexpected);
}
