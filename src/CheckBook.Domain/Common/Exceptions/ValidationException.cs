namespace CheckBook.Domain.Common.Exceptions
{
    /// <summary>
    /// Thrown when input validation fails.
    /// Translated to HTTP 400 Bad Request by ExceptionMiddleware.
    /// </summary>
    public class ValidationException : Exception
    {
        public ValidationException(string message) : base(message) { }
    }
}
