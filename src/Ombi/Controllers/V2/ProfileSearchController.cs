using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Ombi.Api.External.ExternalApis.Radarr;
using Ombi.Api.External.ExternalApis.Radarr.Models;
using Ombi.Api.External.ExternalApis.Sonarr;
using Ombi.Api.External.ExternalApis.Sonarr.Models;
using Ombi.Api.External.ExternalApis.TheMovieDb;
using Ombi.Core.Engine;
using Ombi.Core.Settings;
using Ombi.Core.Services;
using Ombi.Helpers;
using Ombi.Settings.Settings.Models.External;
using Ombi.Store.Repository.Requests;

namespace Ombi.Controllers.V2
{
    // Provider IDs, not request IDs. Record a personal request only after a validated
    // search is accepted. Never register a library item, move a file, or delete media.
    [Authorize(Roles = OmbiRoles.Admin + "," + OmbiRoles.PowerUser + "," + OmbiRoles.SelectQualityProfile)]
    public class ProfileSearchController : V2Controller
    {
        private readonly IRadarrV3Api _radarr;
        private readonly ISonarrV3Api _sonarr;
        private readonly IMovieDbApi _tmdb;
        private readonly ISettingsService<RadarrSettings> _radarrSettings;
        private readonly ISettingsService<Radarr4KSettings> _radarr4KSettings;
        private readonly ISettingsService<SonarrSettings> _sonarrSettings;
        private readonly IMovieRequestRepository _movies;
        private readonly ITvRequestRepository _tv;
        private readonly ILogger<ProfileSearchController> _logger;
        private readonly IProfileSearchRequestRecorder _recorder;

        public ProfileSearchController(IRadarrV3Api radarr, ISonarrV3Api sonarr, IMovieDbApi tmdb,
            ISettingsService<RadarrSettings> radarrSettings, ISettingsService<Radarr4KSettings> radarr4KSettings,
            ISettingsService<SonarrSettings> sonarrSettings, IMovieRequestRepository movies,
            ITvRequestRepository tv, ILogger<ProfileSearchController> logger, IProfileSearchRequestRecorder recorder)
        {
            _radarr = radarr;
            _sonarr = sonarr;
            _tmdb = tmdb;
            _radarrSettings = radarrSettings;
            _radarr4KSettings = radarr4KSettings;
            _sonarrSettings = sonarrSettings;
            _movies = movies;
            _tv = tv;
            _logger = logger;
            _recorder = recorder;
        }

        private bool CanSearch => User.Identity?.IsAuthenticated == true && !User.IsInRole(OmbiRoles.Disabled) &&
            (User.IsInRole(OmbiRoles.Admin) || User.IsInRole(OmbiRoles.PowerUser) || User.IsInRole(OmbiRoles.SelectQualityProfile));

        private bool IsPrivileged => User.IsInRole(OmbiRoles.Admin) || User.IsInRole(OmbiRoles.PowerUser);

        private static RequestEngineResult Fail(string message) => new RequestEngineResult { Result = false, ErrorMessage = message };
        private static RequestEngineResult Success(string message) => new RequestEngineResult { Result = true, Message = message };

        private async Task<RadarrSettings> MovieSettings(bool is4K) => is4K
            ? await _radarr4KSettings.GetSettingsAsync()
            : await _radarrSettings.GetSettingsAsync();

        private async Task<MovieResponse> FindMovie(int tmdbId, RadarrSettings settings)
        {
            var matches = (await _radarr.GetMoviesForCleanup(settings.ApiKey, settings.FullUri))?
                .Where(x => x != null && x.tmdbId == tmdbId && x.id > 0).ToList();
            return matches?.Count == 1 ? matches[0] : null;
        }

        private async Task<SonarrSeries> FindSeries(int tmdbId, SonarrSettings settings)
        {
            // Never infer identity from title or confuse TMDB and TVDB numeric IDs.
            var external = await _tmdb.GetTvExternals(tmdbId);
            if (external == null || external.tvdb_id <= 0 || (external.id > 0 && external.id != tmdbId)) return null;
            var matches = (await _sonarr.GetSeriesForCleanup(settings.ApiKey, settings.FullUri))?
                .Where(x => x != null && x.id > 0 && x.tvdbId == external.tvdb_id).ToList();
            if (matches?.Count != 1) return null;
            var series = matches[0];
            return series.tmdbId > 0 && series.tmdbId != tmdbId ? null : series;
        }

        // Used only on otherwise unrequested/unavailable details pages. A false result is
        // advisory; the POST always resolves the identity again from live Arr data.
        [HttpGet("movie/{tmdbId:int}/{is4K:bool}")]
        public async Task<bool> MovieManaged(int tmdbId, bool is4K)
        {
            if (!CanSearch || tmdbId <= 0) return false;
            try
            {
                var settings = await MovieSettings(is4K);
                return settings?.Enabled == true && !settings.AddOnly && await FindMovie(tmdbId, settings) != null;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not resolve managed movie {TmdbId}", tmdbId);
                return false;
            }
        }

        [HttpGet("tv/{tmdbId:int}")]
        public async Task<bool> TvManaged(int tmdbId)
        {
            if (!CanSearch || tmdbId <= 0) return false;
            try
            {
                var settings = await _sonarrSettings.GetSettingsAsync();
                return settings?.Enabled == true && !settings.AddOnly && await FindSeries(tmdbId, settings) != null;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not resolve managed series {TmdbId}", tmdbId);
                return false;
            }
        }

        public sealed class SearchScopeEpisode
        {
            public int SeasonNumber { get; set; }
            public int EpisodeNumber { get; set; }
            public string Title { get; set; }
        }

        [HttpGet("tv/{tmdbId:int}/scope")]
        public async Task<SearchScopeEpisode[]> TvScope(int tmdbId)
        {
            if (!CanSearch || tmdbId <= 0) return Array.Empty<SearchScopeEpisode>();
            try
            {
                var settings = await _sonarrSettings.GetSettingsAsync();
                if (settings?.Enabled != true || settings.AddOnly) return Array.Empty<SearchScopeEpisode>();
                var series = await FindSeries(tmdbId, settings);
                if (series == null || !series.monitored) return Array.Empty<SearchScopeEpisode>();
                return (await _sonarr.GetEpisodesForCleanup(series.id, settings.ApiKey, settings.FullUri))?
                    .Where(x => x != null && x.seriesId == series.id && x.id > 0 && x.monitored)
                    .Select(x => new SearchScopeEpisode { SeasonNumber = x.seasonNumber, EpisodeNumber = x.episodeNumber, Title = x.title })
                    .OrderBy(x => x.SeasonNumber).ThenBy(x => x.EpisodeNumber).ToArray() ?? Array.Empty<SearchScopeEpisode>();
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not resolve Sonarr search scope for TMDB {TmdbId}", tmdbId);
                return Array.Empty<SearchScopeEpisode>();
            }
        }

        private async Task<RequestEngineResult> RecordAcceptedSearch(ProfileSearchRequestPlan plan)
        {
            try { return await _recorder.Record(plan); }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Arr accepted a profile search but the personal request could not be confirmed");
                return Fail("Arr accepted the search, but the personal request could not be confirmed. Check Requests and Arr before retrying.");
            }
        }

        [HttpPost("movie/{tmdbId:int}/{is4K:bool}")]
        public async Task<RequestEngineResult> SearchMovie(int tmdbId, bool is4K, [FromQuery] int? qualityProfileId)
        {
            if (!CanSearch) return Fail("You do not have permission to change profiles.");
            if (tmdbId <= 0 || !qualityProfileId.HasValue || qualityProfileId.Value < 0)
                return Fail("A valid movie identity and explicit quality profile are required.");
            try
            {
                // Existing requests retain their approval/denial rules, persistence and
                // request-specific retry path. Do not let this route bypass them.
                var existing = await _movies.GetRequestAsync(tmdbId);
                if (existing != null && (is4K ? existing.Has4KRequest : !existing.Has4KRequest || existing.RequestedDate != default))
                    return Fail("This movie has an existing request for this version. Use its request retry action.");

                var settings = await MovieSettings(is4K);
                if (settings?.Enabled != true || settings.AddOnly) return Fail("Radarr is disabled or configured for add-only operation.");
                var match = await FindMovie(tmdbId, settings);
                if (match == null) return Fail("No unique matching movie is registered in the selected Radarr instance. Import Plex-only content into Radarr first; no files or requests were changed.");
                var movie = await _radarr.GetMovie(match.id, settings.ApiKey, settings.FullUri);
                if (movie == null || movie.id != match.id || movie.tmdbId != tmdbId)
                    return Fail("Radarr movie identity could not be revalidated.");
                if (!movie.monitored) return Fail("The movie is not monitored in Radarr. Enable monitoring there before retrying.");
                var profile = qualityProfileId.Value;
                if (profile == 0 && !int.TryParse(settings.DefaultQualityProfile, out profile))
                    return Fail("The configured default Radarr profile is invalid.");
                if (profile <= 0 || (await _radarr.GetProfiles(settings.ApiKey, settings.FullUri))?.Any(x => x != null && x.id == profile) != true)
                    return Fail("The selected Radarr profile is no longer available.");
                // The movie table shares a single owner between standard and 4K variants.
                // Do not invent a second row or reassign the other variant's owner.
                var plan = existing == null ? await _recorder.PrepareMovie(tmdbId, is4K, profile) : null;
                if (plan?.Error != null) return Fail(plan.Error);
                if (existing == null && plan?.Movie == null) return Fail("A personal movie request could not be prepared.");
                CancellationToken.ThrowIfCancellationRequested();
                if (movie.qualityProfileId != profile)
                {
                    movie.qualityProfileId = profile;
                    var updated = await _radarr.UpdateMovie(movie, settings.ApiKey, settings.FullUri);
                    if (updated == null || updated.id != movie.id || updated.tmdbId != tmdbId || updated.qualityProfileId != profile)
                        return Fail("Radarr did not confirm the profile change. Check Radarr before retrying.");
                }
                if (!await _radarr.MovieSearch(new[] { movie.id }, settings.ApiKey, settings.FullUri))
                    return Fail("Radarr did not accept the search. The profile may already have changed; check Radarr before retrying.");
                _logger.LogInformation("Media-level Radarr profile search for TMDB {TmdbId} (4K: {Is4K}, profile {ProfileId}) by {User}", tmdbId, is4K, profile, User.Identity.Name);
                return plan == null ? Success("Radarr accepted the profile and search command; an existing movie record was retained.") : await RecordAcceptedSearch(plan);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Media-level Radarr search failed for TMDB {TmdbId}", tmdbId);
                return Fail("Radarr search could not be confirmed. The profile may already have changed; check Radarr before retrying.");
            }
        }

        [HttpPost("tv/{tmdbId:int}")]
        public async Task<RequestEngineResult> SearchTv(int tmdbId, [FromQuery] int? qualityProfileId,
            [FromQuery] int? seasonNumber = null, [FromQuery] int? episodeNumber = null)
        {
            if (!CanSearch) return Fail("You do not have permission to change profiles.");
            if (tmdbId <= 0 || !qualityProfileId.HasValue || qualityProfileId.Value < 0 ||
                seasonNumber < 0 || episodeNumber <= 0 || (episodeNumber.HasValue && !seasonNumber.HasValue))
                return Fail("A valid series identity, explicit profile and valid search scope are required.");
            try
            {
                var settings = await _sonarrSettings.GetSettingsAsync();
                if (settings?.Enabled != true || settings.AddOnly) return Fail("Sonarr is disabled or configured for add-only operation.");
                var match = await FindSeries(tmdbId, settings);
                if (match == null) return Fail("No unique matching series is registered in Sonarr. Import Plex-only content into Sonarr first; no files or requests were changed.");
                var series = await _sonarr.GetSeriesById(match.id, settings.ApiKey, settings.FullUri);
                if (series == null || series.id != match.id || series.tvdbId != match.tvdbId || (series.tmdbId > 0 && series.tmdbId != tmdbId))
                    return Fail("Sonarr series identity could not be revalidated.");
                if (!series.monitored) return Fail("The series is not monitored in Sonarr. Enable monitoring there before retrying.");
                // A series-wide action must not circumvent pending or denied request approvals.
                // Match either provider identity (including consolidated Sonarr parents).
                if (!IsPrivileged && await _tv.GetChild().AnyAsync(x =>
                    (x.ParentRequest.ExternalProviderId == tmdbId || x.ParentRequest.TvDbId == series.tvdbId) &&
                    (!x.Approved || x.Denied == true), CancellationToken))
                    return Fail("This series has pending or denied requests. Use an approved request's scoped retry action instead.");
                var profile = qualityProfileId.Value;
                var configured = string.Equals(series.seriesType, "anime", StringComparison.OrdinalIgnoreCase) &&
                    int.TryParse(settings.QualityProfileAnime, out var animeProfile) && animeProfile > 0
                    ? settings.QualityProfileAnime : settings.QualityProfile;
                if (profile == 0 && !int.TryParse(configured, out profile))
                    return Fail("The configured default Sonarr profile is invalid.");
                if (profile <= 0 || (await _sonarr.GetProfiles(settings.ApiKey, settings.FullUri))?.Any(x => x != null && x.id == profile) != true)
                    return Fail("The selected Sonarr profile is no longer available.");
                // Resolve the explicit scope against live Sonarr episode IDs before mutation.
                // Only monitored episodes are included; do not change season/episode monitoring.
                var episodes = (await _sonarr.GetEpisodesForCleanup(series.id, settings.ApiKey, settings.FullUri))?
                    .Where(x => x != null && x.seriesId == series.id && x.id > 0 && x.monitored &&
                        (!seasonNumber.HasValue || x.seasonNumber == seasonNumber.Value) &&
                        (!episodeNumber.HasValue || x.episodeNumber == episodeNumber.Value)).ToList();
                if (episodes == null || episodes.Count == 0 || (episodeNumber.HasValue && episodes.Count != 1))
                    return Fail("No unique eligible monitored episode scope was found in Sonarr.");
                var ids = episodes.Select(x => x.id).Distinct().ToArray();
                var hasRequest = await _tv.GetChild().AnyAsync(x => x.ParentRequest.ExternalProviderId == tmdbId ||
                    x.ParentRequest.TvDbId == series.tvdbId, CancellationToken);
                var plan = hasRequest ? null : await _recorder.PrepareTv(tmdbId, series, episodes, profile);
                if (plan?.Error != null) return Fail(plan.Error);
                if (!hasRequest && plan?.Child == null) return Fail("A personal TV request could not be prepared.");
                CancellationToken.ThrowIfCancellationRequested();
                if (series.qualityProfileId != profile)
                {
                    series.qualityProfileId = profile;
                    var updated = await _sonarr.UpdateSeries(series, settings.ApiKey, settings.FullUri);
                    if (updated == null || updated.id != series.id || updated.tvdbId != series.tvdbId || updated.qualityProfileId != profile)
                        return Fail("Sonarr did not confirm the series profile change. Check Sonarr before retrying.");
                }
                if (!await _sonarr.EpisodeSearch(ids, settings.ApiKey, settings.FullUri))
                    return Fail("Sonarr did not accept the search. The series profile may already have changed; check Sonarr before retrying.");
                _logger.LogInformation("Media-level Sonarr profile search for TMDB {TmdbId}, profile {ProfileId}, {Count} episodes by {User}", tmdbId, profile, ids.Length, User.Identity.Name);
                return plan == null ? Success("Sonarr accepted the series profile and search command; existing requests were retained.") : await RecordAcceptedSearch(plan);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Media-level Sonarr search failed for TMDB {TmdbId}", tmdbId);
                return Fail("Sonarr search could not be confirmed. The series profile may already have changed; check Sonarr before retrying.");
            }
        }
    }
}
