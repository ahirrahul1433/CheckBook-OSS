using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace CheckBook.Application.Administration.Interfaces
{
    public interface IBackupEncryptionService
    {
        bool IsKeyConfigured();
        Task<byte[]> EncryptAsync(byte[] plaintext, CancellationToken cancellationToken = default);
        Task<byte[]> EncryptAsync(Stream plaintextStream, CancellationToken cancellationToken = default);
        Task<byte[]> DecryptAsync(byte[] encryptedPackage, CancellationToken cancellationToken = default);
        Task<byte[]> DecryptAsync(Stream encryptedStream, CancellationToken cancellationToken = default);
    }
}
