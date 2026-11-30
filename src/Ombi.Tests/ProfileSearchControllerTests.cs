using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using MockQueryable.Moq;
using Moq;
using NUnit.Framework;
using Ombi.Api.External.ExternalApis.Radarr;
using Ombi.Api.External.ExternalApis.Radarr.Models;
using Ombi.Api.External.ExternalApis.Radarr.Models.V3;
using Ombi.Api.External.ExternalApis.Sonarr;
using Ombi.Api.External.ExternalApis.Sonarr.Models;
using Ombi.Api.External.ExternalApis.TheMovieDb;
using TvExternals = Ombi.Api.External.ExternalApis.TheMovieDb.Models.TvExternals;
using Ombi.Controllers.V2;
using Ombi.Core.Settings;
using Ombi.Core.Services;
using Ombi.Core.Engine;
using Ombi.Helpers;
using Ombi.Settings.Settings.Models.External;
using Ombi.Store.Entities.Requests;
using Ombi.Store.Repository.Requests;
using MovieResponse = Ombi.Api.External.ExternalApis.Radarr.Models.MovieResponse;

namespace Ombi.Tests
{
    [TestFixture]
    public class ProfileSearchControllerTests
    {
        private Mock<IRadarrV3Api> _radarr;
        private Mock<ISonarrV3Api> _sonarr;
        private Mock<IMovieDbApi> _tmdb;
        private Mock<IMovieRequestRepository> _movies;
        private Mock<ITvRequestRepository> _tv;
        private Mock<IProfileSearchRequestRecorder> _recorder;
        private Mock<ISettingsService<RadarrSettings>> _radarrSettings;
        private Mock<ISettingsService<Radarr4KSettings>> _radarr4KSettings;
        private Mock<ISettingsService<SonarrSettings>> _sonarrSettings;
        private ProfileSearchController _controller;
        private RadarrSettings _normal;
        private Radarr4KSettings _fourK;
        private SonarrSettings _seriesSettings;
        private MovieResponse _movie;
        private SonarrSeries _series;
        private List<Episode> _episodes;

        [SetUp]
        public void Setup()
        {
            _radarr = new Mock<IRadarrV3Api>();
            _sonarr = new Mock<ISonarrV3Api>();
            _tmdb = new Mock<IMovieDbApi>();
            _movies = new Mock<IMovieRequestRepository>();
            _tv = new Mock<ITvRequestRepository>();
            _recorder = new Mock<IProfileSearchRequestRecorder>();
            _recorder.Setup(x => x.PrepareMovie(It.IsAny<int>(), It.IsAny<bool>(), It.IsAny<int>()))
                .ReturnsAsync(new ProfileSearchRequestPlan { Movie = new MovieRequests { RequestedUserId = "tester-id" } });
            _recorder.Setup(x => x.PrepareTv(It.IsAny<int>(), It.IsAny<SonarrSeries>(), It.IsAny<IReadOnlyCollection<Episode>>(), It.IsAny<int>()))
                .ReturnsAsync(new ProfileSearchRequestPlan { Child = new ChildRequests { RequestedUserId = "tester-id" } });
            _recorder.Setup(x => x.Record(It.IsAny<ProfileSearchRequestPlan>()))
                .ReturnsAsync(new RequestEngineResult { Result = true, RequestId = 42 });
            _radarrSettings = new Mock<ISettingsService<RadarrSettings>>();
            _radarr4KSettings = new Mock<ISettingsService<Radarr4KSettings>>();
            _sonarrSettings = new Mock<ISettingsService<SonarrSettings>>();
            _normal = new RadarrSettings { Enabled = true, ApiKey = "normal", Ip = "localhost", Port = 7878, DefaultQualityProfile = "7" };
            _fourK = new Radarr4KSettings { Enabled = true, ApiKey = "4k", Ip = "localhost", Port = 7879, DefaultQualityProfile = "8" };
            _seriesSettings = new SonarrSettings { Enabled = true, ApiKey = "tv", Ip = "localhost", Port = 8989, QualityProfile = "7", QualityProfileAnime = "8" };
            _radarrSettings.Setup(x => x.GetSettingsAsync()).ReturnsAsync(_normal);
            _radarr4KSettings.Setup(x => x.GetSettingsAsync()).ReturnsAsync(_fourK);
            _sonarrSettings.Setup(x => x.GetSettingsAsync()).ReturnsAsync(_seriesSettings);
            _movies.Setup(x => x.GetRequestAsync(It.IsAny<int>())).ReturnsAsync((MovieRequests)null);
            _tv.Setup(x => x.GetChild()).Returns(new List<ChildRequests>().AsQueryable().BuildMock());
            _movie = new MovieResponse { id = 101, tmdbId = 10, monitored = true, qualityProfileId = 1, path = "/media/movie" };
            _radarr.Setup(x => x.GetMoviesForCleanup(It.IsAny<string>(), It.IsAny<string>())).ReturnsAsync(new List<MovieResponse> { _movie });
            _radarr.Setup(x => x.GetMovie(101, It.IsAny<string>(), It.IsAny<string>())).ReturnsAsync(_movie);
            _radarr.Setup(x => x.GetProfiles(It.IsAny<string>(), It.IsAny<string>())).ReturnsAsync(new List<RadarrV3QualityProfile> { new RadarrV3QualityProfile { id = 7 }, new RadarrV3QualityProfile { id = 8 } });
            _radarr.Setup(x => x.UpdateMovie(It.IsAny<MovieResponse>(), It.IsAny<string>(), It.IsAny<string>())).ReturnsAsync((MovieResponse m, string k, string u) => m);
            _radarr.Setup(x => x.MovieSearch(It.IsAny<int[]>(), It.IsAny<string>(), It.IsAny<string>())).ReturnsAsync(true);
            _tmdb.Setup(x => x.GetTvExternals(20)).ReturnsAsync(new TvExternals { id = 20, tvdb_id = 200 });
            _series = new SonarrSeries { id = 201, tvdbId = 200, tmdbId = 20, monitored = true, qualityProfileId = 1, path = "/media/tv" };
            _episodes = new List<Episode> {
                new Episode { id = 1, seriesId = 201, seasonNumber = 1, episodeNumber = 1, monitored = true },
                new Episode { id = 2, seriesId = 201, seasonNumber = 1, episodeNumber = 2, monitored = false },
                new Episode { id = 3, seriesId = 201, seasonNumber = 2, episodeNumber = 1, monitored = true },
                new Episode { id = 4, seriesId = 999, seasonNumber = 1, episodeNumber = 1, monitored = true },
            };
            _sonarr.Setup(x => x.GetSeriesForCleanup(It.IsAny<string>(), It.IsAny<string>())).ReturnsAsync(new[] { _series });
            _sonarr.Setup(x => x.GetSeriesById(201, It.IsAny<string>(), It.IsAny<string>())).ReturnsAsync(_series);
            _sonarr.Setup(x => x.GetEpisodesForCleanup(201, It.IsAny<string>(), It.IsAny<string>())).ReturnsAsync(_episodes);
            _sonarr.Setup(x => x.GetProfiles(It.IsAny<string>(), It.IsAny<string>())).ReturnsAsync(new[] { new SonarrProfile { id = 7 }, new SonarrProfile { id = 8 } });
            _sonarr.Setup(x => x.UpdateSeries(It.IsAny<SonarrSeries>(), It.IsAny<string>(), It.IsAny<string>())).ReturnsAsync((SonarrSeries m, string k, string u) => m);
            _sonarr.Setup(x => x.EpisodeSearch(It.IsAny<int[]>(), It.IsAny<string>(), It.IsAny<string>())).ReturnsAsync(true);
            _controller = new ProfileSearchController(_radarr.Object, _sonarr.Object, _tmdb.Object, _radarrSettings.Object, _radarr4KSettings.Object, _sonarrSettings.Object, _movies.Object, _tv.Object, NullLogger<ProfileSearchController>.Instance, _recorder.Object);
            SetRoles(OmbiRoles.SelectQualityProfile);
        }

        private void SetRoles(params string[] roles)
        {
            var claims = roles.Select(x => new Claim(ClaimTypes.Role, x)).ToList();
            claims.Add(new Claim(ClaimTypes.Name, "tester"));
            _controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(claims, "test")) } };
        }

        [TestCase(OmbiRoles.Admin)]
        [TestCase(OmbiRoles.PowerUser)]
        [TestCase(OmbiRoles.SelectQualityProfile)]
        public async Task ManagedMovie_NoRequest_ChangesProfileAndSearches(string role)
        {
            SetRoles(role);
            var result = await _controller.SearchMovie(10, false, 7);
            Assert.That(result.Result, Is.True);
            Assert.That(result.RequestId, Is.EqualTo(42));
            _recorder.Verify(x => x.PrepareMovie(10, false, 7), Times.Once);
            _recorder.Verify(x => x.Record(It.Is<ProfileSearchRequestPlan>(p => p.Movie.RequestedUserId == "tester-id")), Times.Once);
            Assert.That(_movie.path, Is.EqualTo("/media/movie"));
            _radarr.Verify(x => x.UpdateMovie(It.Is<MovieResponse>(m => m.qualityProfileId == 7 && m.monitored), "normal", _normal.FullUri), Times.Once);
            _radarr.Verify(x => x.MovieSearch(It.Is<int[]>(ids => ids.SequenceEqual(new[] { 101 })), "normal", _normal.FullUri), Times.Once);
        }

        [Test]
        public async Task FourK_UsesOnlyFourKInstanceAndConfiguredDefault()
        {
            Assert.That((await _controller.SearchMovie(10, true, 0)).Result, Is.True);
            _radarr.Verify(x => x.UpdateMovie(It.Is<MovieResponse>(m => m.qualityProfileId == 8), "4k", _fourK.FullUri), Times.Once);
            _radarr.Verify(x => x.GetMoviesForCleanup("normal", It.IsAny<string>()), Times.Never);
            _recorder.Verify(x => x.PrepareMovie(10, true, 8), Times.Once);
        }

        [TestCase("RequestMovie")]
        [TestCase("Disabled")]
        public async Task UnauthorizedMovieAndTv_DoNotWrite(string role)
        {
            SetRoles(role == "Disabled" ? new[] { OmbiRoles.Disabled, OmbiRoles.SelectQualityProfile } : new[] { role });
            Assert.That((await _controller.SearchMovie(10, false, 7)).Result, Is.False);
            Assert.That((await _controller.SearchTv(20, 7)).Result, Is.False);
            _radarr.Verify(x => x.GetMoviesForCleanup(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
            _sonarr.Verify(x => x.GetSeriesForCleanup(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
        }

        [Test]
        public async Task ExistingPendingMovieCannotBypassRequestApproval()
        {
            _movies.Setup(x => x.GetRequestAsync(10)).ReturnsAsync(new MovieRequests { Id = 40, Approved = false });
            Assert.That((await _controller.SearchMovie(10, false, 7)).Result, Is.False);
            _radarr.Verify(x => x.UpdateMovie(It.IsAny<MovieResponse>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never);
        }

        [TestCase(null)]
        [TestCase(-1)]
        [TestCase(999)]
        public async Task InvalidProfile_NoMovieMutation(int? profile)
        {
            Assert.That((await _controller.SearchMovie(10, false, profile)).Result, Is.False);
            _radarr.Verify(x => x.UpdateMovie(It.IsAny<MovieResponse>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never);
            _radarr.Verify(x => x.MovieSearch(It.IsAny<int[]>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never);
        }

        [Test]
        public async Task UnmanagedMovie_NoAutomaticAddOrSearch()
        {
            _radarr.Setup(x => x.GetMoviesForCleanup(It.IsAny<string>(), It.IsAny<string>())).ReturnsAsync(new List<MovieResponse>());
            var result = await _controller.SearchMovie(10, false, 7);
            Assert.That(result.Result, Is.False);
            Assert.That(result.ErrorMessage, Does.Contain("Import Plex-only"));
            _radarr.Verify(x => x.MovieSearch(It.IsAny<int[]>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never);
        }

        [TestCase(null, null, new int[] { 1, 3 })]
        [TestCase(1, null, new int[] { 1 })]
        [TestCase(2, 1, new int[] { 3 })]
        public async Task ManagedTv_NoRequest_ScopesSearchToMonitoredEpisodes(int? season, int? episode, int[] expected)
        {
            Assert.That((await _controller.SearchTv(20, 7, season, episode)).Result, Is.True);
            Assert.That(_series.path, Is.EqualTo("/media/tv"));
            _sonarr.Verify(x => x.UpdateSeries(It.Is<SonarrSeries>(s => s.qualityProfileId == 7 && s.monitored), "tv", _seriesSettings.FullUri), Times.Once);
            _sonarr.Verify(x => x.EpisodeSearch(It.Is<int[]>(ids => ids.SequenceEqual(expected)), "tv", _seriesSettings.FullUri), Times.Once);
            Assert.That(_episodes[1].monitored, Is.False);
            _recorder.Verify(x => x.PrepareTv(20, _series, It.Is<IReadOnlyCollection<Episode>>(e => e.Select(v => v.id).SequenceEqual(expected)), 7), Times.Once);
            _recorder.Verify(x => x.Record(It.IsAny<ProfileSearchRequestPlan>()), Times.Once);
        }

        [Test]
        public async Task TvPendingChildBlocksSeriesLevelSearchForRegularUser()
        {
            var child = new ChildRequests { Id = 1, Approved = false, ParentRequest = new TvRequests { ExternalProviderId = 20, TvDbId = 200 } };
            _tv.Setup(x => x.GetChild()).Returns(new List<ChildRequests> { child }.AsQueryable().BuildMock());
            Assert.That((await _controller.SearchTv(20, 7)).Result, Is.False);
            _sonarr.Verify(x => x.UpdateSeries(It.IsAny<SonarrSeries>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never);
        }

        [Test]
        public async Task TvScopeWithNoMonitoredEpisodeDoesNotChangeProfile()
        {
            Assert.That((await _controller.SearchTv(20, 7, 1, 2)).Result, Is.False);
            _sonarr.Verify(x => x.UpdateSeries(It.IsAny<SonarrSeries>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never);
        }

        [Test]
        public async Task TvConflictingProviderIdentityFailsClosed()
        {
            _series.tmdbId = 21;
            Assert.That((await _controller.SearchTv(20, 7)).Result, Is.False);
            _sonarr.Verify(x => x.UpdateSeries(It.IsAny<SonarrSeries>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never);
        }

        [Test]
        public async Task SearchRejectionIsNotReportedAsSuccess()
        {
            _radarr.Setup(x => x.MovieSearch(It.IsAny<int[]>(), It.IsAny<string>(), It.IsAny<string>())).ReturnsAsync(false);
            Assert.That((await _controller.SearchMovie(10, false, 7)).Result, Is.False);
            _sonarr.Setup(x => x.EpisodeSearch(It.IsAny<int[]>(), It.IsAny<string>(), It.IsAny<string>())).ReturnsAsync(false);
            Assert.That((await _controller.SearchTv(20, 7)).Result, Is.False);
            _recorder.Verify(x => x.Record(It.IsAny<ProfileSearchRequestPlan>()), Times.Never);
        }

        [Test]
        public async Task FailedPreparationDoesNotChangeProfileOrSubmitSearch()
        {
            _recorder.Setup(x => x.PrepareMovie(10, false, 7)).ReturnsAsync(new ProfileSearchRequestPlan { Error = "Quota exceeded" });
            Assert.That((await _controller.SearchMovie(10, false, 7)).ErrorMessage, Is.EqualTo("Quota exceeded"));
            _radarr.Verify(x => x.UpdateMovie(It.IsAny<MovieResponse>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never);
            _radarr.Verify(x => x.MovieSearch(It.IsAny<int[]>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never);
            _recorder.Verify(x => x.Record(It.IsAny<ProfileSearchRequestPlan>()), Times.Never);
        }

        [Test]
        public async Task AcceptedSearchWithFailedRecordReportsPartialFailure()
        {
            _recorder.Setup(x => x.Record(It.IsAny<ProfileSearchRequestPlan>())).ThrowsAsync(new System.InvalidOperationException());
            var result = await _controller.SearchMovie(10, false, 7);
            Assert.That(result.Result, Is.False);
            Assert.That(result.ErrorMessage, Does.Contain("Arr accepted the search"));
            _radarr.Verify(x => x.MovieSearch(It.IsAny<int[]>(), It.IsAny<string>(), It.IsAny<string>()), Times.Once);
        }

        [Test]
        public async Task TvWithExistingApprovedRequestDoesNotCreateAnother()
        {
            var child = new ChildRequests { Id = 1, Approved = true, ParentRequest = new TvRequests { ExternalProviderId = 20, TvDbId = 200 } };
            _tv.Setup(x => x.GetChild()).Returns(new List<ChildRequests> { child }.AsQueryable().BuildMock());
            Assert.That((await _controller.SearchTv(20, 7)).Result, Is.True);
            _recorder.Verify(x => x.Record(It.IsAny<ProfileSearchRequestPlan>()), Times.Never);
        }
    }
}
