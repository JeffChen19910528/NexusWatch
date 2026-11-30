namespace NexusWatch.Server.Services;

public enum ErrorKind { Invalid, Conflict, NotFound, Unauthorized }

/// <summary>Why an operation was refused. Services stay independent of HTTP; the API layer chooses the status code.</summary>
public sealed record ServiceError(ErrorKind Kind, string Message = "")
{
    public static readonly ServiceError NotFound = new(ErrorKind.NotFound);
    public static ServiceError Invalid(string message) => new(ErrorKind.Invalid, message);
    public static ServiceError Conflict(string message) => new(ErrorKind.Conflict, message);
    public static ServiceError Unauthorized(string message) => new(ErrorKind.Unauthorized, message);
}
