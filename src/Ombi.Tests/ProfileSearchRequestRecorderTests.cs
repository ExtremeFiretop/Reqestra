using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NUnit.Framework;
using Ombi.Api.External.ExternalApis.Sonarr.Models;
using Ombi.Api.External.ExternalApis.TheMovieDb;
using Ombi.Api.External.ExternalApis.TheMovieDb.Models;
using Ombi.Core.Helpers;
using Ombi.Core.Models;
using Ombi.Core.Services;
using Ombi.Helpers;
using Ombi.Store.Context;
using Ombi.Store.Entities;
using Ombi.Store.Entities.Requests;
using Ombi.Store.Repository.Requests;
using Episode = Ombi.Api.External.ExternalApis.Sonarr.Models.Episode;

namespace Ombi.Tests
{
    [TestFixture]
    public class ProfileSearchRequestRecorderTests
    {
        private sealed class TestContext : OmbiContext
        {
            public TestContext(DbContextOptions<TestContext> options) : base(options) { }
        }

        private SqliteConnection _connection;
        private TestContext _db;
        private Mock<ICurrentUser> _currentUser;
        private Mock<IRequestLimitService> _limits;
        private Mock<IMovieDbApi> _tmdb;
        private Mock<IMediaCacheService> _cache;
        private ProfileSearchRequestRecorder _recorder;
        private OmbiUser _user;

        [SetUp]
        public async Task Setup()
        {
            _connection = new SqliteConnection("Data Source=:memory:");
            await _connection.OpenAsync();
            _db = new TestContext(new DbContextOptionsBuilder<TestContext>().UseSqlite(_connection).Options);
            await _db.Database.EnsureCreatedAsync();
            _user = new OmbiUser { Id = "personal-owner", UserName = "tester", NormalizedUserName = "TESTER", StreamingCountry = "CA" };
            _db.Users.Add(_user);
            await _db.SaveChangesAsync();
            _currentUser = new Mock<ICurrentUser>();
            _currentUser.Setup(x => x.GetUser()).ReturnsAsync(_user);
            _limits = new Mock<IRequestLimitService>();
            _limits.Setup(x => x.GetRemainingMovieRequests(It.IsAny<OmbiUser>(), It.IsAny<DateTime>())).ReturnsAsync(new RequestQuotaCountModel { HasLimit = false });
            _limits.Setup(x => x.GetRemainingTvRequests(It.IsAny<OmbiUser>(), It.IsAny<DateTime>())).ReturnsAsync(new RequestQuotaCountModel { HasLimit = false });
            _tmdb = new Mock<IMovieDbApi>();
            _tmdb.Setup(x => x.GetMovieInformationWithExtraInfo(10, "en")).ReturnsAsync(new MovieResponseDto { Id = 10, Title = "Movie", ReleaseDate = "2020-01-01" });
            _tmdb.Setup(x => x.GetTVInfo("20", "en")).ReturnsAsync(new TvInfo { id = 20, name = "Series", number_of_seasons = 2 });
            _cache = new Mock<IMediaCacheService>();
            _cache.Setup(x => x.Purge()).Returns(Task.CompletedTask);
            _recorder = new ProfileSearchRequestRecorder(_db, _currentUser.Object, _limits.Object, _tmdb.Object, _cache.Object, NullLogger<ProfileSearchRequestRecorder>.Instance);
        }

        [TearDown]
        public async Task TearDown()
        {
            await _db.DisposeAsync();
            await _connection.DisposeAsync();
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task MovieIsOwnedByCallerAndHasCorrectVariantAndLog(bool is4K)
        {
            var plan = await _recorder.PrepareMovie(10, is4K, 7);
            Assert.That(plan.Error, Is.Null);
            Assert.That(await _db.MovieRequests.CountAsync(), Is.Zero);
            var result = await _recorder.Record(plan);
            Assert.That(result.Result, Is.True, result.ErrorMessage);
            _db.ChangeTracker.Clear();
            var request = await new MovieRequestRepository(_db).GetAll(_user.Id).SingleAsync();
            Assert.That(request.Id, Is.EqualTo(result.RequestId));
            Assert.That(request.RequestedUserId, Is.EqualTo(_user.Id));
            Assert.That(request.Approved, Is.EqualTo(!is4K));
            Assert.That(request.Approved4K, Is.EqualTo(is4K));
            Assert.That(request.Has4KRequest, Is.EqualTo(is4K));
            Assert.That(request.Available || request.Available4K, Is.False);
            Assert.That(request.QualityOverride, Is.EqualTo(is4K ? 0 : 7));
            Assert.That(request.QualityOverride4K, Is.EqualTo(is4K ? 7 : 0));
            Assert.That(request.RequestedDate == default, Is.EqualTo(is4K));
            Assert.That(request.RequestedDate4k == default, Is.EqualTo(!is4K));
            var log = await _db.RequestLogs.SingleAsync();
            Assert.That(log.UserId, Is.EqualTo(_user.Id));
            Assert.That(log.RequestId, Is.EqualTo(request.Id));
            Assert.That(log.RequestType, Is.EqualTo(RequestType.Movie));
            _cache.Verify(x => x.Purge(), Times.Once);
        }

        [Test]
        public async Task MovieDuplicateDoesNotCreateAnotherRowOrLog()
        {
            Assert.That((await _recorder.Record(await _recorder.PrepareMovie(10, false, 7))).Result, Is.True);
            var duplicate = await _recorder.Record(await _recorder.PrepareMovie(10, true, 8));
            Assert.That(duplicate.Result, Is.False);
            Assert.That(await _db.MovieRequests.CountAsync(), Is.EqualTo(1));
            Assert.That(await _db.RequestLogs.CountAsync(), Is.EqualTo(1));
            Assert.That((await _db.MovieRequests.SingleAsync()).Has4KRequest, Is.False);
        }

        private static Episode[] Episodes() => new[]
        {
            new Episode { id = 10, seasonNumber = 1, episodeNumber = 2, title = "One" },
            new Episode { id = 11, seasonNumber = 2, episodeNumber = 4, title = "Two" }
        };

        [TestCase(false)]
        [TestCase(true)]
        public async Task TvCreatesExactlySelectedEpisodeScopeAndPersonalChild(bool existingEmptyParent)
        {
            if (existingEmptyParent)
            {
                _db.TvRequests.Add(new TvRequests { ExternalProviderId = 20, TvDbId = 200, Title = "Series" });
                await _db.SaveChangesAsync();
            }
            var plan = await _recorder.PrepareTv(20, new SonarrSeries { tvdbId = 200 }, Episodes(), 8);
            var result = await _recorder.Record(plan);
            Assert.That(result.Result, Is.True, result.ErrorMessage);
            _db.ChangeTracker.Clear();
            var child = await new TvRequestRepository(_db).GetChild(_user.Id).SingleAsync();
            Assert.That(child.Id, Is.EqualTo(result.RequestId));
            Assert.That(child.ParentRequest.ExternalProviderId, Is.EqualTo(20));
            Assert.That(child.ParentRequest.TvDbId, Is.EqualTo(200));
            Assert.That(child.QualityOverride, Is.EqualTo(8));
            Assert.That(child.Approved, Is.True);
            Assert.That(child.Available, Is.False);
            Assert.That(child.SeasonRequests.OrderBy(x => x.SeasonNumber).SelectMany(s => s.Episodes.Select(e => (s.SeasonNumber, e.EpisodeNumber))),
                Is.EqualTo(new[] { (1, 2), (2, 4) }));
            Assert.That(child.SeasonRequests.SelectMany(s => s.Episodes).All(e => e.Requested && e.Approved && !e.Available), Is.True);
            Assert.That(await _db.TvRequests.CountAsync(), Is.EqualTo(1));
            var log = await _db.RequestLogs.SingleAsync();
            Assert.That(log.EpisodeCount, Is.EqualTo(2));
            Assert.That(log.UserId, Is.EqualTo(_user.Id));
            Assert.That(log.RequestId, Is.EqualTo(child.Id));
        }

        [Test]
        public async Task QuotaAndMissingUserFailBeforeRecording()
        {
            _limits.Setup(x => x.GetRemainingMovieRequests(It.IsAny<OmbiUser>(), It.IsAny<DateTime>())).ReturnsAsync(new RequestQuotaCountModel { HasLimit = true, Remaining = 0 });
            Assert.That((await _recorder.PrepareMovie(10, false, 7)).Error, Does.Contain("quota"));
            _limits.Setup(x => x.GetRemainingTvRequests(It.IsAny<OmbiUser>(), It.IsAny<DateTime>())).ReturnsAsync(new RequestQuotaCountModel { HasLimit = true, Remaining = 1 });
            Assert.That((await _recorder.PrepareTv(20, new SonarrSeries { tvdbId = 200 }, Episodes(), 8)).Error, Does.Contain("quota"));
            _currentUser.Setup(x => x.GetUser()).ReturnsAsync((OmbiUser)null);
            Assert.That((await _recorder.PrepareMovie(10, false, 7)).Error, Does.Contain("owner"));
            Assert.That(await _db.RequestLogs.CountAsync(), Is.Zero);
        }

        [Test]
        public async Task QuotaChangeAfterSearchPreventsInsertAndLog()
        {
            var plan = await _recorder.PrepareMovie(10, false, 7);
            _limits.Setup(x => x.GetRemainingMovieRequests(It.IsAny<OmbiUser>(), It.IsAny<DateTime>())).ReturnsAsync(new RequestQuotaCountModel { HasLimit = true, Remaining = 0 });
            Assert.That((await _recorder.Record(plan)).Result, Is.False);
            Assert.That(await _db.MovieRequests.CountAsync(), Is.Zero);
            Assert.That(await _db.RequestLogs.CountAsync(), Is.Zero);
        }
    }
}
