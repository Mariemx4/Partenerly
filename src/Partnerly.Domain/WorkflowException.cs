namespace Partnerly.Domain;

public sealed class WorkflowException(string message) : Exception(message);
