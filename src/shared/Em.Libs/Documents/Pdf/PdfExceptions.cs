namespace Em.Documents.Pdf;

/// <summary>The base class of the errors raised when a PDF file is read, edited or saved.</summary>
public class PdfException : Exception
{
    /// <summary>Creates an exception with a default message.</summary>
    public PdfException() : base("The PDF operation failed.")
    {
    }

    /// <summary>Creates an exception with the given message.</summary>
    /// <param name="message">What went wrong.</param>
    public PdfException(string message) : base(message)
    {
    }

    /// <summary>Creates an exception with the given message and the error that caused it.</summary>
    /// <param name="message">What went wrong.</param>
    /// <param name="innerException">The underlying error.</param>
    public PdfException(string message, Exception innerException) : base(message, innerException)
    {
    }
}

/// <summary>
/// Raised when the input is not a PDF file, or is damaged beyond what the reader repairs: no document catalog,
/// a page tree that leads to no page, or an object stream that cannot be decoded.
/// </summary>
public sealed class PdfFormatException : PdfException
{
    /// <summary>Creates an exception with a default message.</summary>
    public PdfFormatException() : base("The data is not a readable PDF file.")
    {
    }

    /// <summary>Creates an exception with the given message.</summary>
    /// <param name="message">What is wrong with the file.</param>
    public PdfFormatException(string message) : base(message)
    {
    }

    /// <summary>Creates an exception with the given message and the error that caused it.</summary>
    /// <param name="message">What is wrong with the file.</param>
    /// <param name="innerException">The underlying error.</param>
    public PdfFormatException(string message, Exception innerException) : base(message, innerException)
    {
    }
}

/// <summary>
/// Raised when the file is encrypted (its trailer names an encryption dictionary). Encrypted files are refused,
/// including those whose user password is empty, because the reader does not decrypt.
/// </summary>
public sealed class PdfEncryptedException : PdfException
{
    /// <summary>Creates an exception with a default message.</summary>
    public PdfEncryptedException() : base("The PDF file is encrypted; encrypted files are not supported.")
    {
    }

    /// <summary>Creates an exception with the given message.</summary>
    /// <param name="message">Why the file was refused.</param>
    public PdfEncryptedException(string message) : base(message)
    {
    }

    /// <summary>Creates an exception with the given message and the error that caused it.</summary>
    /// <param name="message">Why the file was refused.</param>
    /// <param name="innerException">The underlying error.</param>
    public PdfEncryptedException(string message, Exception innerException) : base(message, innerException)
    {
    }
}

/// <summary>Raised when the input goes beyond one of the limits set by <see cref="PdfReadOptions"/>.</summary>
public sealed class PdfLimitExceededException : PdfException
{
    /// <summary>Creates an exception with a default message.</summary>
    public PdfLimitExceededException() : base("The PDF file exceeds a configured reading limit.")
    {
    }

    /// <summary>Creates an exception with the given message.</summary>
    /// <param name="message">Which limit was exceeded.</param>
    public PdfLimitExceededException(string message) : base(message)
    {
    }

    /// <summary>Creates an exception with the given message and the error that caused it.</summary>
    /// <param name="message">Which limit was exceeded.</param>
    /// <param name="innerException">The underlying error.</param>
    public PdfLimitExceededException(string message, Exception innerException) : base(message, innerException)
    {
    }
}
