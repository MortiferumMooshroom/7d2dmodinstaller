using System.Collections.Concurrent;

namespace ModManager.Api.Services;

public sealed class ModCacheService
{
    private static readonly TimeSpan Ttl = TimeSpan.FromMinutes(3);
    private readonly ConcurrentDictionary<string, CacheEntry> _cache = new();

    private sealed class CacheEntry
    {
        public SemaphoreSlim Gate { get; } = new(1, 1);
        public string? Json { get; set; }
        public DateTime ExpiresAt { get; set; }
    }

    public async Task<string> GetOrFetchJsonAsync(
        string cacheKey,
        Func<Task<string>> factory,
        CancellationToken ct = default)
    {
        var entry = _cache.GetOrAdd(cacheKey, _ => new CacheEntry());

        if (entry.Json is not null && DateTime.UtcNow < entry.ExpiresAt)
            return entry.Json;

        await entry.Gate.WaitAsync(ct);
        try
        {
            if (entry.Json is not null && DateTime.UtcNow < entry.ExpiresAt)
                return entry.Json;

            var response = await factory();
            entry.Json = response;
            entry.ExpiresAt = DateTime.UtcNow.Add(Ttl);
            return response;
        }
        finally
        {
            entry.Gate.Release();
        }
    }
}
