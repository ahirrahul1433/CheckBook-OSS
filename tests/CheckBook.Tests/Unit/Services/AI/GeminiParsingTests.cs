using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using CheckBook.Infrastructure.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace CheckBook.Tests.Unit.Services.AI
{
    public class GeminiParsingTests
    {
        private sealed class CapturingHandler : HttpMessageHandler
        {
            public HttpRequestMessage? LastRequest { get; private set; }
            public string ResponseJson { get; init; } = "{}";

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                LastRequest = request;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(ResponseJson, Encoding.UTF8, "application/json")
                });
            }
        }

        private sealed class SingleHandlerHttpClientFactory(HttpMessageHandler handler) : IHttpClientFactory
        {
            public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
        }

        [Fact]
        public async Task ExtractGeminiTextAsync_Skips_ThoughtTrue_Part_And_Returns_Json_From_Parts1()
        {
            var geminiResponse = JsonSerializer.Serialize(new
            {
                candidates = new[]
                {
                    new
                    {
                        content = new
                        {
                            parts = new object[]
                            {
                                new { thought = true, text = "Let me think step by step about this bill..." },
                                new { text = "{\"isOrder\":true,\"partyHint\":\"Demo Party\",\"items\":[{\"productHint\":\"Groundnut Oil\",\"quantity\":5}]}" }
                            }
                        }
                    }
                }
            });

            using var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(geminiResponse, Encoding.UTF8, "application/json")
            };

            var extracted = await HybridAiModelProvider.ExtractGeminiTextAsync(response, CancellationToken.None);

            Assert.NotNull(extracted);
            Assert.DoesNotContain("Let me think", extracted);
            Assert.Contains("\"partyHint\":\"Demo Party\"", extracted);
        }

        [Fact]
        public void MultimodalOrderParser_Parses_MarkdownFenced_BillJson_Cleanly()
        {
            const string fenced = """
                Here is the extracted bill JSON:
                ```json
                {
                  "isOrder": true,
                  "supplierName": "Khodiyar Oil Mill",
                  "supplierGstin": "24AABCK1234F1Z5",
                  "billNo": "INV-2026-091",
                  "billDate": "2026-12-01",
                  "items": [
                    {
                      "productName": "Groundnut Oil 15kg Tin",
                      "quantity": 10,
                      "rate": 2450.50
                    }
                  ]
                }
                ```
                """;

            var payload = MultimodalOrderParser.TryParseAiOrderJson(fenced, NullLogger.Instance);

            Assert.NotNull(payload);
            Assert.True(payload!.IsOrder);
            Assert.Equal("Khodiyar Oil Mill", payload.PartyHint);
            Assert.Equal("24AABCK1234F1Z5", payload.PartyGstin);
            Assert.Equal("INV-2026-091", payload.BillNo);
            var line = Assert.Single(payload.Items);
            Assert.Equal("Groundnut Oil 15kg Tin", line.ProductHint);
            Assert.Equal(10m, line.Quantity);
            Assert.Equal(2450.50m, line.Rate);
        }

        [Fact]
        public async Task HybridAiModelProvider_Sends_ApiKey_In_Header_Not_QueryString()
        {
            var handler = new CapturingHandler
            {
                ResponseJson = "{\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"{\\\"ok\\\":true}\"}]}}]}"
            };

            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Ai:PrimaryProvider"] = "Gemini",
                    ["Ai:AllowExternalProvider"] = "true",
                    ["Ai:GeminiApiKey"] = "dummy-gemini-key-12345"
                })
                .Build();

            var provider = new HybridAiModelProvider(
                new SingleHandlerHttpClientFactory(handler),
                config,
                NullLogger<HybridAiModelProvider>.Instance);

            var result = await provider.GenerateMultimodalJsonAsync(
                "sys",
                "usr",
                new byte[] { 1, 2, 3 },
                "image/png",
                CancellationToken.None);

            Assert.Equal("{\"ok\":true}", result);
            Assert.NotNull(handler.LastRequest);
            Assert.DoesNotContain("key=", handler.LastRequest!.RequestUri!.ToString());
            Assert.True(handler.LastRequest.Headers.TryGetValues("x-goog-api-key", out var values));
            Assert.Equal("dummy-gemini-key-12345", Assert.Single(values));
        }
    }
}
