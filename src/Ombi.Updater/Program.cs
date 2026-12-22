using System;
using System.IO;
using System.Text.RegularExpressions;
using CommandLine;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Serilog;

namespace Ombi.Updater
{
    class Program
    {
        static int Main(string[] args)
        {
            if (args.Length == 1 && args[0] == "--isolatedCheck")
                return IsolatedBroker.CheckLayout();
            if (args.Length > 0 && args[0] == "--isolatedBroker")
                return IsolatedBroker.Run(args);

            var options = CheckArgs(args);
            if (options == null || string.IsNullOrWhiteSpace(options.ApplicationPath) ||
                !Path.IsPathFullyQualified(options.ApplicationPath))
            {
                Console.Error.WriteLine("A fully-qualified --applicationPath is required for the updater.");
                return 2;
            }

            try
            {
                var serviceCollection = new ServiceCollection();
                ConfigureServices(serviceCollection, options.ApplicationPath);
                using var serviceProvider = serviceCollection.BuildServiceProvider();
                if (!string.IsNullOrWhiteSpace(options.RecoverBackup))
                {
                    // Operator-only offline restoration after an interrupted updater.
                    // Refuse to replace binaries while a matching application is running.
                    var processProvider = serviceProvider.GetRequiredService<IProcessProvider>();
                    if (processProvider.Exists("Ombi") ||
                        (!string.Equals(options.ProcessName, "Ombi", StringComparison.OrdinalIgnoreCase) &&
                         processProvider.Exists(options.ProcessName)))
                        throw new InvalidOperationException("Stop Reqestra before using offline rollback.");
                    UpdateFileTransaction.RecoverOffline(options.ApplicationPath, options.RecoverBackup);
                }
                else
                {
                    serviceProvider.GetRequiredService<IInstaller>().Start(options);
                }
                return 0;
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Reqestra updater failed");
                Console.Error.WriteLine("Reqestra updater failed; see the updater log for details.");
                return 1;
            }
            finally
            {
                try { RemoveDetachedTask(options); }
                finally { Log.CloseAndFlush(); }
            }
        }

        private static void ConfigureServices(IServiceCollection serviceCollection, string applicationPath)
        {
            var logDirectory = Path.Combine(applicationPath, "Logs");
            Directory.CreateDirectory(logDirectory);
            Log.Logger = new LoggerConfiguration()
                .MinimumLevel.Debug()
                .WriteTo.File(Path.Combine(logDirectory, "updater-.log"),
                    rollingInterval: RollingInterval.Day)
                .Enrich.FromLogContext()
                .CreateLogger();
            // Connect the ILogger<Installer> instance to the Serilog file sink.
            serviceCollection.AddLogging(builder => builder.AddSerilog(Log.Logger, dispose: false));

            var configuration = new ConfigurationBuilder()
                .SetBasePath(AppContext.BaseDirectory)
                .Build();
            serviceCollection.AddSingleton(configuration);
            serviceCollection.AddTransient<IInstaller, Installer>();
            serviceCollection.AddTransient<IProcessProvider, ProcessProvider>();
        }

        private static void RemoveDetachedTask(StartupOptions options)
        {
            var name = options?.ScheduledTaskName;
            if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(name))
            {
                return;
            }

            // Never allow an arbitrary task name from the command line to be deleted.
            if (!Regex.IsMatch(name, @"\AReqestraUpdater-[0-9a-f]{32}\z",
                    RegexOptions.CultureInvariant))
            {
                Console.Error.WriteLine("Invalid updater task name; refusing task deletion.");
                return;
            }

            try
            {
                var schedulerType = Type.GetTypeFromProgID("Schedule.Service")
                    ?? throw new InvalidOperationException("Windows Task Scheduler unavailable.");
                dynamic scheduler = Activator.CreateInstance(schedulerType);
                scheduler.Connect();
                scheduler.GetFolder("\\").DeleteTask(name, 0);
            }
            catch (Exception ex)
            {
                // The task has no triggers, so if cleanup fails it cannot rerun itself.
                Log.Warning("Unable to remove one-time updater task ({ErrorType})", ex.GetType().Name);
                Console.Error.WriteLine("Unable to remove one-time updater task: " + ex.GetType().Name);
            }
        }

        private static StartupOptions CheckArgs(string[] args)
        {
            var result = Parser.Default.ParseArguments<StartupOptions>(args);
            StartupOptions opts = null;
            result.WithParsed(options => opts = options);
            return opts;
        }
    }

    public class StartupOptions
    {
        [Option("processname", Required = false, Default = "Ombi")]
        public string ProcessName { get; set; }
        [Option("applicationPath", Required = false)]
        public string ApplicationPath { get; set; }
        [Option("processId", Required = false)]
        public int OmbiProcessId { get; set; }
        [Option("host", Required = false)]
        public string Host { get; set; }
        [Option("storage", Required = false)]
        public string Storage { get; set; }
        [Option("windowsServiceName", Required = false)]
        public string WindowsServiceName { get; set; }
        [Option("scheduledTaskName", Required = false)]
        public string ScheduledTaskName { get; set; }
        [Option("expectedVersion", Required = false)]
        public string ExpectedVersion { get; set; }
        [Option("recoverBackup", Required = false)]
        public string RecoverBackup { get; set; }

        public bool IsWindowsService => !string.IsNullOrEmpty(WindowsServiceName);
    }
}
