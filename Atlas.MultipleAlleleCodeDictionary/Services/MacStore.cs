using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Atlas.MultipleAlleleCodeDictionary.Services;

/// <summary>
/// The single, process-wide set of known MACs.
/// </summary>
/// <remarks>
/// <para>
/// MAC data is append-only and immutable once published, so it needs a plain lookup table rather than a general purpose
/// expiring cache: one dictionary, held for the lifetime of the process, instead of one cache entry (plus one lazy wrapper)
/// per MAC.
/// </para>
///
/// <para>
/// The HLA of each MAC is held compactly, not as a string. A data refresh loads all MACs: more than a million, with HLA
/// strings of hundreds of characters on average. As .NET strings, they took too much memory for an EP1 plan (see ATL-629).
/// The strings are lists of alleles separated by '/', and the whole table has far fewer distinct alleles (for example
/// "01:01" or "02") than a 2-byte index can count. So each distinct allele is held once, in a shared table, and each MAC
/// holds a 2-byte index per allele: about a quarter of the memory of the strings. The HLA string is built again on each
/// read, which costs one string per read, about as much as the split that every caller then does.
/// </para>
/// </remarks>
internal interface IMacStore
{
    /// <summary>
    /// How many MACs are currently held. Note this is only the full set of MACs once <see cref="WarmOnce"/> has run.
    /// </summary>
    int Count { get; }

    bool TryGetMac(string macCode, out MacValue mac);

    void AddMac(string macCode, MacValue mac);

    /// <summary>
    /// Runs <paramref name="warmAction"/> at most once, however many times, and from however many threads, this is called.
    /// Concurrent callers all await the same warm. A warm that throws does not count, so it may be retried.
    /// </summary>
    /// <param name="warmAction">Expected to fill this store, via <see cref="AddMac"/>.</param>
    Task WarmOnce(Func<Task> warmAction);
}

/// <inheritdoc />
internal sealed class MacStore : IMacStore
{
    private const char AlleleSeparator = '/';

    /// <summary>
    /// Indexes are stored as <see cref="ushort"/>, so the token table holds at most this many alleles. A MAC with an allele
    /// that does not fit is held as its HLA string instead, so the store stays correct, only less compact.
    /// </summary>
    internal const int MaxTokenCount = ushort.MaxValue + 1;

    // Ordinal comparison: MAC codes are upper-case ASCII identifiers, so there is no reason to pay for culture-aware hashing.
    private readonly ConcurrentDictionary<string, EncodedMac> macs = new(StringComparer.Ordinal);

    // The token table. Only written under tokenLock. Read without the lock: a token's index is only ever stored in a MAC
    // after the token is in the array that `tokens` refers to. A slot never changes once it holds a token, and when the
    // table grows, the tokens are copied to a new array before `tokens` refers to it.
    private readonly object tokenLock = new();
    private readonly Dictionary<string, ushort> tokenIds = new(StringComparer.Ordinal);
    private string[] tokens = new string[1024];
    private int tokenCount;

    private readonly SemaphoreSlim warmGate = new(1, 1);
    private volatile bool isWarm;

    public int Count => macs.Count;

    /// <summary>How many distinct alleles the token table holds.</summary>
    internal int TokenCount => Volatile.Read(ref tokenCount);

    public bool TryGetMac(string macCode, out MacValue mac)
    {
        if (!macs.TryGetValue(macCode, out var encoded))
        {
            mac = default;
            return false;
        }

        mac = new MacValue(Decode(encoded), encoded.IsGeneric);
        return true;
    }

    public void AddMac(string macCode, MacValue mac) => macs[macCode] = Encode(mac);

    public async Task WarmOnce(Func<Task> warmAction)
    {
        if (isWarm)
        {
            return;
        }

        await warmGate.WaitAsync();
        try
        {
            if (isWarm)
            {
                return;
            }

            await warmAction();
            isWarm = true;
        }
        finally
        {
            warmGate.Release();
        }
    }

    private EncodedMac Encode(MacValue mac)
    {
        if (mac.Hla == null)
        {
            return new EncodedMac(null, null, mac.IsGeneric);
        }

        var alleles = mac.Hla.Split(AlleleSeparator);
        var ids = new ushort[alleles.Length];

        lock (tokenLock)
        {
            for (var i = 0; i < alleles.Length; i++)
            {
                if (!TryGetOrAddTokenId(alleles[i], out ids[i]))
                {
                    // The table is full: hold this MAC as its string.
                    return new EncodedMac(null, mac.Hla, mac.IsGeneric);
                }
            }
        }

        return new EncodedMac(ids, null, mac.IsGeneric);
    }

    /// <remarks>Only called under <see cref="tokenLock"/>.</remarks>
    private bool TryGetOrAddTokenId(string token, out ushort id)
    {
        if (tokenIds.TryGetValue(token, out id))
        {
            return true;
        }

        if (tokenCount >= MaxTokenCount)
        {
            return false;
        }

        if (tokenCount == tokens.Length)
        {
            var grown = new string[Math.Min(tokens.Length * 2, MaxTokenCount)];
            Array.Copy(tokens, grown, tokenCount);
            Volatile.Write(ref tokens, grown);
        }

        id = (ushort)tokenCount;
        tokens[tokenCount] = token;
        tokenIds.Add(token, id);
        Volatile.Write(ref tokenCount, tokenCount + 1);
        return true;
    }

    private string Decode(EncodedMac encoded)
    {
        if (encoded.TokenIds == null)
        {
            return encoded.Hla;
        }

        var table = Volatile.Read(ref tokens);
        var ids = encoded.TokenIds;

        var length = ids.Length - 1;
        foreach (var id in ids)
        {
            length += table[id].Length;
        }

        return string.Create(length, (table, ids), static (span, state) =>
        {
            var (tokenTable, tokenIdsOfMac) = state;
            var position = 0;
            for (var i = 0; i < tokenIdsOfMac.Length; i++)
            {
                if (i > 0)
                {
                    span[position++] = AlleleSeparator;
                }

                var token = tokenTable[tokenIdsOfMac[i]];
                token.AsSpan().CopyTo(span[position..]);
                position += token.Length;
            }
        });
    }

    /// <summary>
    /// A MAC as held in the store: the indexes of its alleles in the token table, or, when the table is full, its HLA string.
    /// A struct, so that entries live inline in the dictionary's nodes, with no object of their own besides the array.
    /// </summary>
    private readonly record struct EncodedMac(ushort[] TokenIds, string Hla, bool IsGeneric);
}
