namespace VitrineFlow.CnpjEtl;

public sealed class SafeEtlException : Exception
{
    public SafeEtlException(string message)
        : base(message)
    {
    }

    public SafeEtlException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
