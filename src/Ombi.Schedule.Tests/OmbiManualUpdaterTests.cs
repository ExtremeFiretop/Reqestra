using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Moq;
using NUnit.Framework;
using Ombi.Core.Processor;
using Ombi.Core.Settings;
using Ombi.Hubs;
using Ombi.Schedule.Jobs.Ombi;
using Ombi.Schedule.Processor;
using Ombi.Settings.Settings.Models;
using Ombi.Store.Repository;
using Ombi.Updater;
using Quartz;

namespace Ombi.Schedule.Tests
{
    [TestFixture]
    public class OmbiManualUpdaterTests
    {
        [TestCase(false, 0)]
        [TestCase(true, 1)]
        public async Task Execute_WithAutoUpdateDisabled_OnlyManualRequestChecksForUpdate(
            bool manualRequest, int expectedChecks)
        {
            var processor = new Mock<IChangeLogProcessor>();
            processor.Setup(x => x.Process()).ReturnsAsync(new UpdateModel
            {
                UpdateAvailable = false,
                UpdateVersionString = "v4.72.7"
            });
            var settings = new Mock<ISettingsService<UpdateSettings>>();
            settings.Setup(x => x.GetSettingsAsync()).ReturnsAsync(new UpdateSettings
            {
                AutoUpdateEnabled = false,
                TestMode = false
            });
            var context = new Mock<IJobExecutionContext>();
            context.Setup(x => x.MergedJobDataMap).Returns(new JobDataMap
            {
                { OmbiAutomaticUpdater.ManualUpdateJobDataKey, manualRequest }
            });
            var updater = new OmbiAutomaticUpdater(
                Mock.Of<ILogger<OmbiAutomaticUpdater>>(),
                processor.Object,
                settings.Object,
                Mock.Of<IProcessProvider>(),
                Mock.Of<IApplicationConfigRepository>(),
                Mock.Of<INotificationHubService>());

            await updater.Execute(context.Object);

            processor.Verify(x => x.Process(), Times.Exactly(expectedChecks));
        }
    }
}
