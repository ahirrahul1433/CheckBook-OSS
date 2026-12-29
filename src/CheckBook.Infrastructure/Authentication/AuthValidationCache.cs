using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using System;

namespace CheckBook.Infrastructure.Authentication
{
    public sealed record CachedUserAuthSnapshot(
        bool IsActive,
        int TokenVersion,
        string Role,
        int? CompanyId);

    public interface IAuthValidationCache
    {
        bool IsEnabled { get; }
        bool TryGetUser(int userId, out CachedUserAuthSnapshot? snapshot);
        void SetUser(int userId, CachedUserAuthSnapshot snapshot);
        void EvictUser(int userId);
        bool TryGetCompanyActive(int companyId, out bool isActive);
        void SetCompanyActive(int companyId, bool isActive);
        void EvictCompany(int companyId);
    }

    public sealed class AuthValidationCache : IAuthValidationCache
    {
        private readonly IMemoryCache _cache;
        private readonly TimeSpan _ttl;

        public AuthValidationCache(IMemoryCache cache, IConfiguration configuration)
        {
            _cache = cache;
            int ttlSeconds = 30;
            var raw = configuration["Auth:TokenValidationCacheSeconds"];
            if (!string.IsNullOrWhiteSpace(raw) && int.TryParse(raw, out var parsed))
            {
                ttlSeconds = parsed;
            }
            _ttl = ttlSeconds > 0 ? TimeSpan.FromSeconds(ttlSeconds) : TimeSpan.Zero;
        }

        public bool IsEnabled => _ttl > TimeSpan.Zero;

        private static string UserKey(int userId) => $"auth:user:{userId}";
        private static string CompanyKey(int companyId) => $"auth:company:{companyId}";

        public bool TryGetUser(int userId, out CachedUserAuthSnapshot? snapshot)
        {
            if (!IsEnabled)
            {
                snapshot = null;
                return false;
            }
            return _cache.TryGetValue(UserKey(userId), out snapshot);
        }

        public void SetUser(int userId, CachedUserAuthSnapshot snapshot)
        {
            if (!IsEnabled || !snapshot.IsActive) return;
            _cache.Set(UserKey(userId), snapshot, _ttl);
        }

        public void EvictUser(int userId)
        {
            _cache.Remove(UserKey(userId));
        }

        public bool TryGetCompanyActive(int companyId, out bool isActive)
        {
            if (!IsEnabled)
            {
                isActive = false;
                return false;
            }
            return _cache.TryGetValue(CompanyKey(companyId), out isActive);
        }

        public void SetCompanyActive(int companyId, bool isActive)
        {
            if (!IsEnabled || !isActive) return;
            _cache.Set(CompanyKey(companyId), true, _ttl);
        }

        public void EvictCompany(int companyId)
        {
            _cache.Remove(CompanyKey(companyId));
        }
    }
}
