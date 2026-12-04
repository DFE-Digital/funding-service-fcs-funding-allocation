namespace FundingAllocation.Tests.Coverage.Entities
{
    using System;
    using System.Collections.Concurrent;
    using System.Collections.Generic;
    using System.Linq;
    using System.Threading;
    using FluentAssertions;
    using Microsoft.VisualStudio.TestTools.UnitTesting;
    using Moq;
    using SFA.FCT.Framework.Logging;
    using SFA.FCT.Framework.Logging.Bespoke;
    using SFA.FCT.Framework.Logging.NullObjects;

    [TestClass]
    public class CovLoggingTests
    {
        [TestMethod, TestCategory("UnitTest")]
        public void LoggerNullObject_AllLevelsEnabledAndCallsAreNoOps()
        {
            var logger = new LoggerNullObject();
            var ex = new Exception("x");

            logger.LogVerbose("a");
            logger.LogVerbose(1, "a");
            logger.LogVerbose(ex, "a");
            logger.LogInformation("a");
            logger.LogInformation(1, "a");
            logger.LogInformation(ex, "a");
            logger.LogWarning("a");
            logger.LogWarning(1, "a");
            logger.LogWarning(ex, "a");
            logger.LogError(1, "a");
            logger.LogError(1, ex, "a");
            logger.LogCritical(1, "a");
            logger.LogCritical(1, ex, "a");

            logger.IsVerboseEnabled().Should().BeTrue();
            logger.IsInformationEnabled().Should().BeTrue();
            logger.IsWarningEnabled().Should().BeTrue();
            logger.IsErrorEnabled().Should().BeTrue();
            logger.IsCriticalEnabled().Should().BeTrue();

            var correlator = new ActivityCorrelatorNullObject();
            correlator.Start(Guid.NewGuid());
            correlator.Start().Should().NotBe(Guid.Empty);
            correlator.ActivityId.Should().NotBe(Guid.Empty);
            correlator.Finish();
        }

        [TestMethod, TestCategory("UnitTest")]
        public void LogEntry_Create_PopulatesKeysAndMessage()
        {
            var entry = LogEntry.Create("hello", 42, "dep", "role-1", "Worker", LogLevel.Warning);

            entry.Message.Should().EndWith(" : hello");
            entry.EventId.Should().Be(42);
            entry.Level.Should().Be((int)LogLevel.Warning);
            entry.DeploymentId.Should().Be("dep");
            entry.RoleInstance.Should().Be("role-1");
            Guid.TryParse(entry.RowIndex, out _).Should().BeTrue();
            entry.RowKey.Should().Be($"dep__Worker__role-1__{entry.RowIndex}");
            entry.PartitionKey.Should().StartWith("0");
            long.Parse(entry.PartitionKey).Should().BeGreaterThan(0);
        }

        [TestMethod, TestCategory("UnitTest")]
        public void AppServiceEnvironmentAndCloudLogQueue_EnqueueEntriesWithEnvironmentValues()
        {
            var environment = new AppServiceEnvironment("Worker", "r1", "d1");
            environment.GetRoleName().Should().Be("Worker");
            environment.GetRoleId().Should().Be("r1");
            environment.GetDeploymentId().Should().Be("d1");

            var entries = new ConcurrentQueue<LogEntry>();
            new CloudLogQueue(entries, environment).AddEntry(7, "msg", LogLevel.Error);

            entries.TryDequeue(out var entry).Should().BeTrue();
            entry.EventId.Should().Be(7);
            entry.Level.Should().Be((int)LogLevel.Error);
            entry.RowKey.Should().StartWith("d1__Worker__r1__");
            entry.Message.Should().EndWith(" : msg");
        }

        [TestMethod, TestCategory("UnitTest")]
        public void WebJobEnvironment_RoleIdIsZero()
        {
            var environment = new WebJobEnvironment();

            environment.GetRoleId().Should().Be("0");
            environment.GetRoleName().Should().Be(System.Configuration.ConfigurationManager.AppSettings["WEBJOBS_NAME"]);
            environment.GetDeploymentId().Should().Be(System.Configuration.ConfigurationManager.AppSettings["DeploymentId"]);
        }

        [TestMethod, TestCategory("UnitTest")]
        public void BespokeLogWriter_VerboseLevel_FormatsAndForwardsAllEntries()
        {
            var queue = new Mock<ICloudLogQueue>();
            var calls = new List<(int id, string message, LogLevel level)>();
            queue.Setup(q => q.AddEntry(It.IsAny<int>(), It.IsAny<string>(), It.IsAny<LogLevel>()))
                .Callback<int, string, LogLevel>((i, m, l) => calls.Add((i, m, l)));
            var writer = new BespokeLogWriter(queue.Object, LogLevel.Verbose);
            var ex = new Exception("boom");

            writer.IsVerboseEnabled().Should().BeTrue();
            writer.IsInformationEnabled().Should().BeTrue();
            writer.IsWarningEnabled().Should().BeTrue();
            writer.IsErrorEnabled().Should().BeTrue();
            writer.IsCriticalEnabled().Should().BeTrue();

            writer.LogVerbose("v {0}", 1);
            writer.LogVerbose(5, "v2");
            writer.LogVerbose(ex, "v3 ");
            writer.LogInformation("i {0}-{1}", "a", "b");
            writer.LogInformation(6, "i2");
            writer.LogInformation(ex, "i3");
            writer.LogWarning("w");
            writer.LogWarning(7, "w2");
            writer.LogWarning(ex, "w3 ");
            writer.LogError(99, "e {0}", 2);
            writer.LogError(99, ex, "e2 ");
            writer.LogCritical(8, "c");
            writer.LogCritical(9, ex, "c2 ");

            calls.Should().HaveCount(13);
            calls[0].Should().Be((1, "v 1", LogLevel.Verbose));
            calls[1].Should().Be((5, "v2", LogLevel.Verbose));
            calls[2].message.Should().StartWith("v3 System.Object[],boom,");
            calls[3].Should().Be((1, "i a-b", LogLevel.Information));
            calls[4].Should().Be((6, "i2", LogLevel.Information));
            calls[5].level.Should().Be(LogLevel.Information);
            calls[6].Should().Be((1, "w", LogLevel.Warning));
            calls[7].Should().Be((7, "w2", LogLevel.Warning));
            calls[8].message.Should().StartWith("w3 System.Object[],boom,");
            calls[9].Should().Be((1, "e 2", LogLevel.Error));
            calls[10].Should().Match<(int id, string message, LogLevel level)>(c => c.id == 1 && c.level == LogLevel.Error && c.message.StartsWith("e2 System.Object[],boom,"));
            calls[11].Should().Be((8, "c", LogLevel.Critical));
            calls[12].Should().Match<(int id, string message, LogLevel level)>(c => c.id == 9 && c.level == LogLevel.Critical && c.message.StartsWith("c2 System.Object[],boom,"));
        }

        [TestMethod, TestCategory("UnitTest")]
        public void BespokeLogWriter_LowerLevels_SuppressVerboseAndInformation()
        {
            var queue = new Mock<ICloudLogQueue>();
            var warningWriter = new BespokeLogWriter(queue.Object, LogLevel.Warning);

            warningWriter.IsVerboseEnabled().Should().BeFalse();
            warningWriter.IsInformationEnabled().Should().BeFalse();
            warningWriter.LogVerbose("v");
            warningWriter.LogVerbose(1, "v");
            warningWriter.LogVerbose(new Exception(), "v");
            warningWriter.LogInformation("i");
            warningWriter.LogInformation(1, "i");
            warningWriter.LogInformation(new Exception(), "i");
            queue.Verify(q => q.AddEntry(It.IsAny<int>(), It.IsAny<string>(), It.IsAny<LogLevel>()), Times.Never);

            var infoWriter = new BespokeLogWriter(queue.Object, LogLevel.Information);
            infoWriter.IsVerboseEnabled().Should().BeFalse();
            infoWriter.IsInformationEnabled().Should().BeTrue();
            infoWriter.LogInformation("i");
            queue.Verify(q => q.AddEntry(1, "i", LogLevel.Information), Times.Once);
        }

        [TestMethod, TestCategory("UnitTest")]
        public void LoggerFactory_CreateLogger_WithoutEnvironmentReturnsNullObject()
        {
            new LoggerFactory((ICloudEnvironment)null).CreateLogger("src").Should().BeOfType<LoggerNullObject>();
            new LoggerFactory(new AppServiceEnvironment("r", "i", "d"), "conn").CreateLogger("src").Should().BeOfType<BespokeLogWriter>();
            new LoggerFactory(new AppServiceEnvironment("r", "i", "d")).CreateDefaultLogger(LogLevel.Warning).IsVerboseEnabled().Should().BeFalse();
            new LoggerFactory().CreateDefaultLogger(LogLevel.Information, () => new AppServiceEnvironment("r", "i", "d")).IsInformationEnabled().Should().BeTrue();
        }

        [TestMethod, TestCategory("UnitTest")]
        public void LoggerFactory_CreateDefaultAndCoreLogger_DeliverEntriesToSuppliedCallback()
        {
            var received = new ConcurrentQueue<LogEntry>();
            var factory = new LoggerFactory(new AppServiceEnvironment("Worker", "r1", "d1"));

            var logger = factory.CreateDefaultLogger("UseDevelopmentStorage=true", new AppServiceEnvironment("Worker", "r1", "d1"), received.Enqueue);
            var coreLogger = factory.CreateCoreLogger();
            logger.LogWarning("from default");
            coreLogger.LogWarning("from core");

            var deadline = DateTime.UtcNow.AddSeconds(15);
            while (received.Count < 2 && DateTime.UtcNow < deadline)
            {
                Thread.Sleep(100);
            }

            received.Select(e => e.Message).Should().Contain(m => m.EndsWith(" : from default"))
                .And.Contain(m => m.EndsWith(" : from core"));
            received.Should().OnlyContain(e => e.RowKey.StartsWith("d1__Worker__r1__") && e.Level == (int)LogLevel.Warning);
        }

        [TestMethod, TestCategory("UnitTest")]
        public void AzureTableStore_GetTable_ReturnsReferenceWithoutNetworkCall()
        {
            var table = AzureTableStore.GetTable("WADLogsTable", "UseDevelopmentStorage=true");

            table.Name.Should().Be("WADLogsTable");
        }
    }
}
