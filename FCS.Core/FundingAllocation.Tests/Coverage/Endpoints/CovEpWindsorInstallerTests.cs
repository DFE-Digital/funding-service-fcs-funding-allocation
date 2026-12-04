namespace FundingAllocation.Tests.Coverage.Endpoints
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Threading.Tasks;
    using Castle.Windsor;
    using FluentAssertions;
    using FundingAllocation.Repositories;
    using Microsoft.VisualStudio.TestTools.UnitTesting;
    using Moq;
    using SFA.FCT.Framework.Logging.Interfaces;
    using BulkUploadInstaller = global::FundingAllocation.Endpoints.BulkUpload.WindsorInstaller;
    using ReleaseGroupInstaller = global::FundingAllocation.Endpoints.ReleaseGroup.WindsorInstaller;

    [TestClass]
    public class CovEpWindsorInstallerTests
    {
        [TestMethod, TestCategory("UnitTest")]
        public void BulkUploadInstaller_RegistersLoggerAndBulkUploadStatusRepository()
        {
            var logger = Mock.Of<ILogger>();

            using (var container = new WindsorContainer())
            {
                container.Install(new BulkUploadInstaller(logger));

                container.Resolve<ILogger>().Should().BeSameAs(logger);
                container.Kernel.GetHandler(typeof(IBulkUploadStatusRepository)).ComponentModel.Implementation
                    .Should().Be(typeof(BulkUploadStatusRepository));
            }
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task ReleaseGroupInstaller_UseRealDateTrue_RegistersSystemDateRepository()
        {
            var config = CovEpEndpointConfigTestSupport.Configuration(new Dictionary<string, string> { { "UseRealDate", "true" } });

            using (var container = new WindsorContainer())
            {
                container.Install(new ReleaseGroupInstaller(Mock.Of<ILogger>(), config));

                var repository = container.Resolve<IOverrideDateRepository>();
                repository.Should().BeOfType<SystemDateRepository>();
                container.Resolve<IOverrideDateRepository>().Should().BeSameAs(repository, "the system date repository is a singleton");

                var before = DateTime.Now;
                var date = await repository.GetDate();
                date.Should().BeOnOrAfter(before).And.BeOnOrBefore(DateTime.Now);
            }
        }

        [TestMethod, TestCategory("UnitTest")]
        [DataRow("false")]
        [DataRow(null)]
        public void ReleaseGroupInstaller_UseRealDateNotTrue_RegistersTransientOverrideDateRepository(string useRealDate)
        {
            var config = CovEpEndpointConfigTestSupport.Configuration(new Dictionary<string, string> { { "UseRealDate", useRealDate } });

            using (var container = new WindsorContainer())
            {
                container.Install(new ReleaseGroupInstaller(Mock.Of<ILogger>(), config));

                var handler = container.Kernel.GetHandler(typeof(IOverrideDateRepository));
                handler.ComponentModel.Implementation.Should().Be(typeof(OverrideDateRepository));
                handler.ComponentModel.LifestyleType.Should().Be(Castle.Core.LifestyleType.Transient);
                container.Kernel.GetHandlers(typeof(IOverrideDateRepository)).Should().ContainSingle();
            }
        }
    }
}
