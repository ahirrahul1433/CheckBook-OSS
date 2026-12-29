namespace CheckBook.Domain.Common.Exceptions
{
    /// <summary>
    /// Thrown when a business rule is violated (e.g. period locked, insufficient stock).
    /// Translated cleanly by ExceptionMiddleware using HttpStatusCode and ErrorCode.
    /// </summary>
    public class BusinessException : Exception
    {
        public string ErrorCode { get; }
        public int HttpStatusCode { get; }

        public BusinessException(
            string message,
            string errorCode = "BUSINESS_RULE_VIOLATION",
            int httpStatusCode = 400) : base(message)
        {
            ErrorCode = errorCode;
            HttpStatusCode = httpStatusCode;
        }

        public BusinessException(
            string message,
            Exception innerException,
            string errorCode = "BUSINESS_RULE_VIOLATION",
            int httpStatusCode = 400) : base(message, innerException)
        {
            ErrorCode = errorCode;
            HttpStatusCode = httpStatusCode;
        }
    }

    public sealed class DocumentAuditedException(string message)
        : BusinessException(message, "DOCUMENT_AUDITED", 409);

    public sealed class SelfAuditForbiddenException(string message)
        : BusinessException(message, "SELF_AUDIT_FORBIDDEN", 403);

    public sealed class DuplicateDocumentNumberException(string message)
        : BusinessException(message, "DUPLICATE_DOCUMENT_NUMBER", 409);
}
