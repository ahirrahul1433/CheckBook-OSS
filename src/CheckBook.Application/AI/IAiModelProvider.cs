using System.Threading;
using System.Threading.Tasks;

namespace CheckBook.Application.AI
{
    public interface IAiModelProvider
    {
        string ProviderName { get; }
        Task<string?> GenerateJsonAsync(string systemPrompt, string userPrompt, CancellationToken ct = default);
        Task<string?> GenerateTextAsync(string systemPrompt, string userPrompt, CancellationToken ct = default);
        Task<string?> GenerateMultimodalJsonAsync(string systemPrompt, string userPrompt, byte[] mediaBytes, string mimeType, CancellationToken ct = default);
    }
}
