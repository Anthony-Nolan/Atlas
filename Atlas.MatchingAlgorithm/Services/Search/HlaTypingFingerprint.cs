using System;
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Atlas.Common.Public.Models.GeneticData;
using Atlas.Common.Public.Models.GeneticData.PhenotypeInfo;

namespace Atlas.MatchingAlgorithm.Services.Search;

/// <summary>
/// A 64-bit fingerprint of a donor's HLA typing. Two typings that are equal (<see cref="PhenotypeInfo{T}.Equals(object)"/>)
/// have the same fingerprint. Two typings that differ have different fingerprints, except for a SHA-256 collision in the
/// first 64 bits.
///
/// <para>
/// A search keeps a fingerprint for each donor in place of the typing itself, so it does not keep the typing objects in memory.
/// </para>
/// </summary>
internal static class HlaTypingFingerprint
{
    /// <summary>
    /// Follows each position in the canonical string. U+001F, the ASCII unit separator: an HLA name never holds a
    /// control character, so no name can forge a boundary.
    /// </summary>
    private const char PositionSeparator = '\u001F';

    /// <summary>
    /// Stands for a null name, so that a null name and an empty name give different strings, as they are different
    /// for <see cref="PhenotypeInfo{T}.Equals(object)"/>. U+001E, the ASCII record separator.
    /// </summary>
    private const char NullName = '\u001E';

    /// <summary>
    /// All loci, DPB1 too: scoring reads DPB1, so two typings that differ only at DPB1 can have different scores.
    /// </summary>
    private static readonly Locus[] LocusOrder = [Locus.A, Locus.B, Locus.C, Locus.Dpb1, Locus.Dqb1, Locus.Drb1];

    private static readonly LocusPosition[] Positions = [LocusPosition.One, LocusPosition.Two];

    public static long Compute(PhenotypeInfo<string> hlaTyping)
    {
        ArgumentNullException.ThrowIfNull(hlaTyping);

        var digest = SHA256.HashData(Encoding.UTF8.GetBytes(Canonicalise(hlaTyping)));

        return BinaryPrimitives.ReadInt64LittleEndian(digest);
    }

    internal static string Canonicalise(PhenotypeInfo<string> hlaTyping)
    {
        var builder = new StringBuilder(128);

        foreach (var locus in LocusOrder)
        {
            foreach (var position in Positions)
            {
                var name = hlaTyping.GetPosition(locus, position);
                if (name == null)
                {
                    builder.Append(NullName);
                }
                else
                {
                    builder.Append(name);
                }

                builder.Append(PositionSeparator);
            }
        }

        return builder.ToString();
    }
}
