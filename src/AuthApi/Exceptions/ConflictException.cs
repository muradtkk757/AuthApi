namespace AuthApi.Exceptions;

public sealed class ConflictException(string message) : Exception(message);
