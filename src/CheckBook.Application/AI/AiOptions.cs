namespace CheckBook.Application.AI
{
    public class AiOptions
    {
        public string PrimaryProvider { get; set; } = "Deterministic";
        public bool AllowExternalProvider { get; set; } = false;
        public bool AllowTenantOllamaEndpoint { get; set; } = false;
        public string? GeminiApiKey { get; set; }
        public string GeminiModel { get; set; } = "gemini-3.5-flash-lite";
        public string OllamaBaseUrl { get; set; } = "http://127.0.0.1:11434";
        public string OllamaModel { get; set; } = "llama3.2:1b";
        public int TimeoutSeconds { get; set; } = 10;
    }
}
