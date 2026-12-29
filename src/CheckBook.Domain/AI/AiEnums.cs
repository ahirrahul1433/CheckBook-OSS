namespace CheckBook.Domain.AI
{
    public enum AiDraftSourceType
    {
        BankSms = 1,
        CallAudio = 2,
        OrderText = 3,
        BillImage = 4,
        ChatPrompt = 5
    }

    public enum AiDraftTargetType
    {
        ReceiptVoucher = 1,
        PaymentVoucher = 2,
        SalesInvoice = 3,
        PurchaseInvoice = 4,
        AmbiguousReview = 5
    }

    public enum AiDraftStatus
    {
        PendingReview = 1,
        Approved = 2,
        Rejected = 3
    }

    public enum AiProviderType
    {
        Deterministic = 0,
        Ollama = 1,
        Gemini = 2,
        OpenAiCompatible = 3,
        Anthropic = 4
    }
}
