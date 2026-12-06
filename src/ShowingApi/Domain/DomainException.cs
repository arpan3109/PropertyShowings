namespace ShowingApi.Domain;

public enum ErrorKind { Validation, NotFound, Conflict }

/// <summary>Business/validation failure that maps to 400 / 404 / 409.</summary>
public class DomainException(ErrorKind kind, string message) : Exception(message)
{
    public ErrorKind Kind { get; } = kind;
}
