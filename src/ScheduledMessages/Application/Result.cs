namespace ScheduledMessages.Application;

/// <summary>An expected outcome. A refusal is returned, not thrown.</summary>
public class Result
{
    protected Result(bool isSuccess, string? error, string? code)
    {
        IsSuccess = isSuccess;
        Error = error;
        Code = code;
    }

    public bool IsSuccess { get; }

    public bool IsFailure => !IsSuccess;

    public string? Error { get; }

    // A stable name for the failure. The client picks the text to show by it, so the wording can change freely
    public string? Code { get; }

    public static Result Success() => new(true, null, null);

    public static Result Failure(string error, string code) => new(false, error, code);

    public static Result<T> Success<T>(T value) => new(value, true, null, null);

    public static Result<T> Failure<T>(string error, string code) => new(default, false, error, code);
}

public sealed class Result<T> : Result
{
    internal Result(T? value, bool isSuccess, string? error, string? code)
        : base(isSuccess, error, code)
    {
        Value = value;
    }

    public T? Value { get; }
}
