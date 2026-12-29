using CheckBook.Application.GST.DTOs;
using System.Threading;
using System.Threading.Tasks;

namespace CheckBook.Application.GST.Interfaces
{
    /// <summary>
    /// Pluggable NIC / GSP e-Invoice IRP adapter interface.
    /// Swap SandboxEInvoiceProvider with a ClearTax/MastersIndia/NIC GSP client in DI without changing controllers.
    /// </summary>
    public interface IEInvoiceProvider
    {
        bool IsSandbox => false;
        Task<EInvoiceGenerationResult> GenerateIrnAsync(EInvoiceGenerationRequest request, CancellationToken ct = default);
        Task<EInvoiceCancelResult> CancelIrnAsync(string irn, string reason, CancellationToken ct = default);
    }
}
