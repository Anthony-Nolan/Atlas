using System.Threading.Tasks;
using Atlas.Client.Models.Search.Requests;
using Atlas.RepeatSearch.Data.Models;
using Atlas.RepeatSearch.Data.Repositories;
using Atlas.RepeatSearch.Validators;
using FluentValidation;

namespace Atlas.RepeatSearch.Services.Search
{
    public interface IRepeatSearchValidator
    {
        /// <summary>
        /// Will throw a validation exception if the provided request is not valid.
        /// If the request is valid, the result set of the original search is marked as used, so the retention job keeps it.
        /// </summary>
        public Task ValidateRepeatSearchAndThrow(RepeatSearchRequest repeatSearchRequest);

        /// <returns>
        /// True if the result set of the original search is not stored yet: there is no set, or it is still being stored.
        /// False if the set is complete, so a repeat search of it can run; and false if the set is being deleted or has expired: it is
        /// never stored again, so validation fails the repeat search at once.
        /// </returns>
        public Task<bool> IsOriginalSearchResultSetNotStoredYet(string originalSearchId);
    }

    internal class RepeatSearchValidator : IRepeatSearchValidator
    {
        private readonly ICanonicalResultSetRepository canonicalResultSetRepository;

        public RepeatSearchValidator(ICanonicalResultSetRepository canonicalResultSetRepository)
        {
            this.canonicalResultSetRepository = canonicalResultSetRepository;
        }

        public async Task ValidateRepeatSearchAndThrow(RepeatSearchRequest repeatSearchRequest)
        {
            var validator = new RepeatSearchRequestValidator();
            await validator.ValidateAndThrowAsync(repeatSearchRequest);

            // The check that the set is complete also marks it as used, in one statement: the retention job then cannot start to delete
            // the set while this repeat search runs, so the result diff never reads a partly deleted set.
            if (!await canonicalResultSetRepository.MarkResultSetUsed(repeatSearchRequest.OriginalSearchId))
            {
                var canonicalSet = await canonicalResultSetRepository.GetCanonicalResultSetSummary(repeatSearchRequest.OriginalSearchId);
                if (IsExpired(canonicalSet))
                {
                    throw new ValidationException(
                        $"Can not run a repeat search for search request with Id: {repeatSearchRequest.OriginalSearchId}, " +
                        "as the stored results of the original search have expired.");
                }

                throw new ValidationException(
                    $"Can not run a repeat search for search request with Id: {repeatSearchRequest.OriginalSearchId}, as there is no record of the original search.");
            }
        }

        public async Task<bool> IsOriginalSearchResultSetNotStoredYet(string originalSearchId)
        {
            var canonicalSet = await canonicalResultSetRepository.GetCanonicalResultSetSummary(originalSearchId);

            // A set in progress is still being stored, so it is not complete yet.
            return canonicalSet is null or { Status: CanonicalResultSetStatus.InProgress };
        }

        private static bool IsExpired(CanonicalResultSet canonicalSet) =>
            canonicalSet is { Status: CanonicalResultSetStatus.Deleting or CanonicalResultSetStatus.Expired };
    }
}