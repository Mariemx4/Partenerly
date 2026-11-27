namespace Partnerly.Application;

public enum ResultStatus { Ok, NotFound, Forbidden, ValidationFailed, Conflict }

/// <summary>Typed outcome of a use case. Web controllers and API endpoints map it to HTTP; exceptions never leak to MVC.</summary>
public sealed class Result
{
    private Result(ResultStatus status, string? message) { Status = status; Message = message; }
    public ResultStatus Status { get; }
    public string? Message { get; }
    public bool Succeeded => Status == ResultStatus.Ok;

    public static Result Ok(string? message = null) => new(ResultStatus.Ok, message);
    public static Result NotFound() => new(ResultStatus.NotFound, null);
    public static Result Forbidden(string? message = null) => new(ResultStatus.Forbidden, message ?? "Your role does not allow this action.");
    public static Result Invalid(string message) => new(ResultStatus.ValidationFailed, message);
    public static Result Conflict(string message) => new(ResultStatus.Conflict, message);
}

public sealed class Result<T>
{
    private Result(ResultStatus status, T? value, string? message) { Status = status; Value = value; Message = message; }
    public ResultStatus Status { get; }
    public T? Value { get; }
    public string? Message { get; }
    public bool Succeeded => Status == ResultStatus.Ok;

    public static Result<T> Ok(T value, string? message = null) => new(ResultStatus.Ok, value, message);
    public static implicit operator Result<T>(T value) => Ok(value);
    public static implicit operator Result<T>(Result failure) =>
        failure.Succeeded ? throw new InvalidOperationException("Use Result<T>.Ok for success.") : new(failure.Status, default, failure.Message);
}
