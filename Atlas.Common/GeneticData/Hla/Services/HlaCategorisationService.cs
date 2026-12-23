using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Text.RegularExpressions;
using Atlas.Common.GeneticData.Hla.Models;
using Atlas.Common.GeneticData.Hla.Models.MolecularHlaTyping;
using Atlas.Common.Utils.Http;

namespace Atlas.Common.GeneticData.Hla.Services
{
    public interface IHlaCategorisationService
    {
        /// <summary>
        /// Tests whether the specified string matches the syntactic pattern of an HLA.
        /// i.e. whether it conforms to the general Regex pattern of one of the supported Typing Categories.
        /// <br/>
        /// Does NOT check whether the exact values of the string are recognised. i.e. non-existent NMDP codes or Field values will NOT be detected.
        /// </summary>
        bool ConformsToValidHlaFormat(string hlaDescriptor);
        HlaTypingCategory GetHlaTypingCategory(string hlaDescriptor);
        bool TryGetHlaTypingCategory(string hlaDescriptor, [NotNullWhen(true)] out HlaTypingCategory? category);

        /// <summary>
        /// Returns <c>true</c> only for a single allele name with the expression suffix <c>N</c>.
        /// <br/>
        /// A name that does not end with <c>N</c> gives <c>false</c>, also when it is not a valid HLA name.
        /// </summary>
        /// <exception cref="AtlasHttpException">The name ends with <c>N</c>, but it is not a valid HLA name.</exception>
        bool IsNullAllele(string hlaName);
    }

    internal class HlaCategorisationService : IHlaCategorisationService
    {
        private const string SingleFieldPattern = "\\d+";
        // Matches WMDA associated antigen codes from v3.65 onwards: always exactly 4 digits, zero-padded
        // where needed (e.g. rel_ser_ser.txt's 0702/0703/...), so a leading zero is valid here.
        private const string AssociatedAntigenPattern = "\\d{4}";
        private static readonly string OptionalExpressionSuffixPattern = MolecularTypingNameConstants.ExpressionSuffixesRegexCharacterGroup + "?";
        private static readonly string MolecularFirstFieldPattern = $"\\{MolecularTypingNameConstants.Prefix}?{SingleFieldPattern}";
        private static readonly string AlleleFinalFieldPattern = SingleFieldPattern + OptionalExpressionSuffixPattern;
        private static readonly string NewAllele = "NEW";
        private const char NullExpressionSuffix = 'N';

        private static readonly string AlleleDesignationPattern =
            $"{MolecularFirstFieldPattern}(:{SingleFieldPattern}){{1,3}}{OptionalExpressionSuffixPattern}";

        private static readonly List<(Regex, HlaTypingCategory)> TypingCategoryRegexes = new()
        {
            (
                CompiledRegex($"^{MolecularFirstFieldPattern}:(?!XX$)[A-Z]{{2,}}$"),
                HlaTypingCategory.NmdpCode
            ),
            (
                CompiledRegex($"^{MolecularFirstFieldPattern}:XX$"),
                HlaTypingCategory.XxCode
            ),
            (
                CompiledRegex($"^{MolecularFirstFieldPattern}(:{SingleFieldPattern}){{2}}G$"),
                HlaTypingCategory.GGroup
            ),
            (
                CompiledRegex($"^{MolecularFirstFieldPattern}:{SingleFieldPattern}P$"),
                HlaTypingCategory.PGroup
            ),
            (
                CompiledRegex($"^{MolecularFirstFieldPattern}:{SingleFieldPattern}g$"),
                HlaTypingCategory.SmallGGroup
            ),
            (
                CompiledRegex($"^(?!0){SingleFieldPattern}$|^{AssociatedAntigenPattern}$"),
                HlaTypingCategory.Serology
            ),
            (
                CompiledRegex($"^{AlleleDesignationPattern}$"),
                HlaTypingCategory.Allele
            ),
            (
                CompiledRegex($"^{AlleleDesignationPattern}(\\/{AlleleDesignationPattern}){{1,}}$"),
                HlaTypingCategory.AlleleStringOfNames
            ),
            (
                CompiledRegex($"^{MolecularFirstFieldPattern}:{AlleleFinalFieldPattern}(\\/{AlleleFinalFieldPattern}){{1,}}$"),
                HlaTypingCategory.AlleleStringOfSubtypes
            ),
            (
                CompiledRegex($"^{NewAllele}$"),
                HlaTypingCategory.NEW
            )
        };

        public bool TryGetHlaTypingCategory(string hlaDescriptor, [NotNullWhen(true)] out HlaTypingCategory? category)
        {
            var name = hlaDescriptor.Trim();

            foreach (var (regex, hlaCategory) in TypingCategoryRegexes)
            {
                if (regex.IsMatch(name))
                {
                    category = hlaCategory;
                    return true;
                }
            }

            category = null;
            return false;
        }

        /// <inheritdoc />
        public bool IsNullAllele(string hlaName) =>
            hlaName.TrimEnd().EndsWith(NullExpressionSuffix)
            && GetHlaTypingCategory(hlaName) == HlaTypingCategory.Allele;

        public HlaTypingCategory GetHlaTypingCategory(string hlaDescriptor)
        {
            if (TryGetHlaTypingCategory(hlaDescriptor, out var category))
            {
                return category.Value;
            }

            throw new AtlasHttpException(HttpStatusCode.BadRequest, $"Typing category of HLA name: {hlaDescriptor} could not be determined. Note: Categoriser is case-sensitive. Please check the case of the HLA typing before submitting again");
        }

        /// <inheritdoc/>
        public bool ConformsToValidHlaFormat(string hlaDescriptor)
        {
            return TryGetHlaTypingCategory(hlaDescriptor, out _);
        }

        private static Regex CompiledRegex(string pattern) => new Regex(pattern, RegexOptions.Compiled);
    }
}