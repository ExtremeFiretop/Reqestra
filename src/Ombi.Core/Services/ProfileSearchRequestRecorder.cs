using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using Ombi.Api.External.ExternalApis.Sonarr.Models;
using Ombi.Api.External.ExternalApis.TheMovieDb;
using Ombi.Core.Engine;
using Ombi.Core.Helpers;
using Ombi.Helpers;
using Ombi.Store.Context;
using Ombi.Store.Entities;
using Ombi.Store.Entities.Requests;
using Ombi.Store.Repository.Requests;

namespace Ombi.Core.Services
{
    // Only called by the permission-gated, live-identity-validated media-level search.
    // Do not send the media again through the ordinary request sender or disable duplicate rules.
    public interface IProfileSearchRequestRecorder
    {
        Task<ProfileSearchRequestPlan> PrepareMovie(int tmdbId, bool is4K, int profile);
        Task<ProfileSearchRequestPlan> PrepareTv(int tmdbId, SonarrSeries series, IReadOnlyCollection<Episode> episodes, int profile);
        Task<RequestEngineResult> Record(ProfileSearchRequestPlan plan);
    }

    public sealed class ProfileSearchRequestPlan
    {
        public MovieRequests Movie { get; init; }
        public TvRequests Series { get; init; }
        public ChildRequests Child { get; init; }
        public string Error { get; init; }
    }

    public sealed class ProfileSearchRequestRecorder : IProfileSearchRequestRecorder
    {
        private readonly OmbiContext _db;
        private readonly ICurrentUser _currentUser;
        private readonly IRequestLimitService _limits;
        private readonly IMovieDbApi _tmdb;
        private readonly IMediaCacheService _cache;
        private readonly ILogger<ProfileSearchRequestRecorder> _logger;

        public ProfileSearchRequestRecorder(OmbiContext db, ICurrentUser currentUser, IRequestLimitService limits,
            IMovieDbApi tmdb, IMediaCacheService cache, ILogger<ProfileSearchRequestRecorder> logger)
        {
            _db = db;
            _currentUser = currentUser;
            _limits = limits;
            _tmdb = tmdb;
            _cache = cache;
            _logger = logger;
        }

        private static ProfileSearchRequestPlan Invalid(string error) => new ProfileSearchRequestPlan { Error = error };
        private static RequestEngineResult Fail(string error) => new RequestEngineResult { Result = false, ErrorMessage = error };
        private static DateTime ParseDate(string value) => DateTime.TryParse(value, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var date) ? date : default;

        public async Task<ProfileSearchRequestPlan> PrepareMovie(int tmdbId, bool is4K, int profile)
        {
            var user = await _currentUser.GetUser();
            if (user == null || string.IsNullOrWhiteSpace(user.Id)) return Invalid("The authenticated request owner could not be resolved.");
            var quota = await _limits.GetRemainingMovieRequests(user);
            if (quota == null || (quota.HasLimit && quota.Remaining < 1)) return Invalid("You have exceeded your movie request quota or it could not be verified.");
            var info = await _tmdb.GetMovieInformationWithExtraInfo(tmdbId, "en");
            if (info == null || info.Id != tmdbId || string.IsNullOrWhiteSpace(info.Title)) return Invalid("Movie metadata could not be verified.");
            var now = DateTime.UtcNow;
            return new ProfileSearchRequestPlan { Movie = new MovieRequests
            {
                TheMovieDbId = tmdbId, Title = info.Title, Overview = info.Overview, ImdbId = info.ImdbId,
                PosterPath = PosterPathHelper.FixPosterPath(info.PosterPath ?? string.Empty), Background = info.BackdropPath,
                ReleaseDate = ParseDate(info.ReleaseDate), Status = info.Status, RequestedUserId = user.Id,
                RequestedDate = is4K ? default : now, RequestedDate4k = is4K ? now : default,
                Is4kRequest = is4K, Has4KRequest = is4K, Approved = !is4K, Approved4K = is4K,
                MarkedAsApproved = is4K ? default : now, MarkedAsApproved4K = is4K ? now : default,
                QualityOverride = is4K ? 0 : profile, QualityOverride4K = is4K ? profile : 0,
                Available = false, Available4K = false, LangCode = "en", Source = RequestSource.Ombi
            }};
        }

        public async Task<ProfileSearchRequestPlan> PrepareTv(int tmdbId, SonarrSeries series, IReadOnlyCollection<Episode> episodes, int profile)
        {
            var user = await _currentUser.GetUser();
            if (user == null || string.IsNullOrWhiteSpace(user.Id)) return Invalid("The authenticated request owner could not be resolved.");
            // Use the same episode coordinates as the already validated Sonarr search. Never
            // manufacture a broader request from TMDB seasons or unmonitored episodes.
            if (episodes.Count == 0 || episodes.Any(x => x.seasonNumber < 0 || x.episodeNumber <= 0) ||
                episodes.Select(x => (x.seasonNumber, x.episodeNumber)).Distinct().Count() != episodes.Count)
                return Invalid("The episode scope could not be represented as a unique personal request.");
            var quota = await _limits.GetRemainingTvRequests(user);
            if (quota == null || (quota.HasLimit && quota.Remaining < episodes.Count)) return Invalid("You have exceeded your episode request quota or it could not be verified.");
            var info = await _tmdb.GetTVInfo(tmdbId.ToString(CultureInfo.InvariantCulture), "en");
            if (info == null || info.id != tmdbId || string.IsNullOrWhiteSpace(info.name)) return Invalid("Series metadata could not be verified.");
            var now = DateTime.UtcNow;
            var child = new ChildRequests
            {
                Title = info.name, RequestedUserId = user.Id, RequestedDate = now, Approved = true,
                MarkedAsApproved = now, Available = false, RequestType = RequestType.TvShow, Source = RequestSource.Ombi,
                QualityOverride = profile, SeriesType = string.Equals(series.seriesType, "anime", StringComparison.OrdinalIgnoreCase)
                    ? SeriesType.Anime : SeriesType.Standard,
                SeasonRequests = episodes.GroupBy(x => x.seasonNumber).OrderBy(x => x.Key).Select(s => new SeasonRequests
                {
                    SeasonNumber = s.Key, Episodes = s.OrderBy(e => e.episodeNumber).Select(e => new EpisodeRequests
                    {
                        EpisodeNumber = e.episodeNumber, Title = e.title, AirDate = e.airDateUtc,
                        Requested = true, Approved = true, Available = false
                    }).ToList()
                }).ToList()
            };
            var parent = new TvRequests
            {
                ExternalProviderId = tmdbId, TvDbId = series.tvdbId, ImdbId = series.imdbId,
                Title = info.name, Overview = info.overview, PosterPath = PosterPathHelper.FixPosterPath(info.poster_path ?? string.Empty),
                Background = info.backdrop_path, ReleaseDate = ParseDate(info.first_air_date), Status = info.status,
                TotalSeasons = info.number_of_seasons, QualityOverride = profile, ChildRequests = new List<ChildRequests> { child }
            };
            return new ProfileSearchRequestPlan { Series = parent, Child = child };
        }

        public async Task<RequestEngineResult> Record(ProfileSearchRequestPlan plan)
        {
            // MySQL/PostgreSQL have retrying EF execution strategies. Enter the strategy
            // explicitly, but do not replay an insert if commit acknowledgement is ambiguous.
            var strategy = _db.Database.CreateExecutionStrategy();
            var result = await strategy.ExecuteAsync(async () =>
            {
                try { return await RecordInTransaction(plan); }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Arr accepted profile search; request transaction could not be confirmed");
                    return Fail("Arr accepted the search, but the personal request could not be confirmed. Check Requests before retrying.");
                }
            });
            if (result.Result)
            {
                try { await _cache.Purge(); }
                catch (Exception ex) { _logger.LogWarning(ex, "Profile search request {RequestId} saved; cache purge failed", result.RequestId); }
            }
            return result;
        }

        private async Task<RequestEngineResult> RecordInTransaction(ProfileSearchRequestPlan plan)
        {
            // Arr has already accepted the command. Recheck ownership and duplicates at write
            // time; save the request and quota/audit log atomically using the existing context.
            // No provider call or file operation occurs inside this transaction.
            await using var transaction = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            BaseRequest request;
            int episodeCount = 0;
            var ownerId = plan.Movie?.RequestedUserId ?? plan.Child?.RequestedUserId;
            var owner = await _db.Users.SingleOrDefaultAsync(x => x.Id == ownerId);
            if (owner == null) return Fail("Search accepted, but the request owner no longer exists.");
            var quota = plan.Movie != null ? await _limits.GetRemainingMovieRequests(owner) : await _limits.GetRemainingTvRequests(owner);
            var count = plan.Movie != null ? 1 : plan.Child?.SeasonRequests.Sum(s => s.Episodes.Count) ?? 0;
            if (count <= 0 || quota == null || (quota.HasLimit && quota.Remaining < count))
                return Fail("Search accepted, but the request quota changed before saving. No request was created.");
            if (plan.Movie != null)
            {
                if (await _db.MovieRequests.AnyAsync(x => x.TheMovieDbId == plan.Movie.TheMovieDbId))
                    return Fail("Radarr accepted the search, but a movie request already exists. No duplicate or ownership change was made.");
                request = plan.Movie;
                _db.MovieRequests.Add(plan.Movie);
            }
            else
            {
                if (plan.Series == null || plan.Child == null) return Fail("Search accepted, but the personal request plan was invalid.");
                var parents = await _db.TvRequests.Include(x => x.ChildRequests)
                    .Where(x => x.ExternalProviderId == plan.Series.ExternalProviderId || x.TvDbId == plan.Series.TvDbId).ToListAsync();
                if (parents.Count > 1 || parents.Any(x => x.ExternalProviderId != plan.Series.ExternalProviderId ||
                    (x.TvDbId > 0 && x.TvDbId != plan.Series.TvDbId) || x.ChildRequests.Any()))
                    return Fail("Sonarr accepted the search, but an existing or ambiguous series request was found. No duplicate or ownership change was made.");
                if (parents.Count == 1)
                {
                    var parent = parents[0];
                    parent.QualityOverride = plan.Series.QualityOverride;
                    if (parent.TvDbId == 0) parent.TvDbId = plan.Series.TvDbId;
                    plan.Child.ParentRequest = parent;
                    _db.ChildRequests.Add(plan.Child);
                }
                else _db.TvRequests.Add(plan.Series);
                request = plan.Child;
                episodeCount = plan.Child.SeasonRequests.Sum(x => x.Episodes.Count);
            }
            await _db.SaveChangesAsync();
            _db.RequestLogs.Add(new RequestLog
            {
                RequestId = request.Id, RequestType = request.RequestType, UserId = request.RequestedUserId,
                RequestDate = request is MovieRequests movie && movie.Has4KRequest ? movie.RequestedDate4k : request.RequestedDate,
                EpisodeCount = episodeCount
            });
            await _db.SaveChangesAsync();
            await transaction.CommitAsync();
            return new RequestEngineResult { Result = true, RequestId = request.Id,
                Message = "Search accepted and a personal request was created. A replacement download is not yet confirmed." };
        }
    }
}
