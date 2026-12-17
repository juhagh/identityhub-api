namespace IdentityHub.Application.Common.Exceptions;

public sealed class RefreshTokenUpdateConcurrencyException : Exception
{
    public RefreshTokenUpdateConcurrencyException()
    {
    }

    public RefreshTokenUpdateConcurrencyException(string message)
        : base(message)
    {
    }

    public RefreshTokenUpdateConcurrencyException(string message, Exception inner)
        : base(message, inner)
    {
    }
}