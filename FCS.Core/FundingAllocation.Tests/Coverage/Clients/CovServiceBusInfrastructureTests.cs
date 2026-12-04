namespace FundingAllocation.Tests.Coverage.Clients
{
    using System;
    using System.Collections.Generic;
    using System.ComponentModel.DataAnnotations;
    using System.IO;
    using System.IO.Compression;
    using System.Linq;
    using System.Text;
    using System.Threading.Tasks;
    using FluentAssertions;
    using FundingAllocation.ServiceBus;
    using FundingAllocation.Storage;
    using Microsoft.VisualStudio.TestTools.UnitTesting;
    using Moq;
    using NServiceBus.MessageMutator;
    using NServiceBus.Pipeline;
    using SFA.FCT.Framework.Logging.Interfaces;

    [TestClass]
    public class CovTransportMessageCompressionMutatorTests
    {
        private Mock<ILogger> _logger;
        private Mock<ILargeMessageStorageService> _storage;
        private TransportMessageCompressionMutator _sut;

        [TestInitialize]
        public void Setup()
        {
            _logger = new Mock<ILogger>();
            _storage = new Mock<ILargeMessageStorageService>();
            _sut = new TransportMessageCompressionMutator(_logger.Object, _storage.Object);
        }

        private static MutateOutgoingTransportMessageContext Outgoing(byte[] body, Dictionary<string, string> headers) =>
            new MutateOutgoingTransportMessageContext(body, new object(), headers, null, null);

        private static byte[] Payload(int size) =>
            Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("{\"a\":\"abcdefghij\"}", size / 18 + 1))).Take(size).ToArray();

        [TestMethod, TestCategory("UnitTest")]
        public async Task MutateOutgoing_SmallMessage_IsLeftUnchanged()
        {
            var body = Payload(500);
            var headers = new Dictionary<string, string>();
            var context = Outgoing(body, headers);

            await _sut.MutateOutgoing(context);

            context.OutgoingBody.Should().Equal(body);
            headers.Should().BeEmpty();
            _storage.VerifyNoOtherCalls();
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task MutateOutgoing_MediumMessage_IsCompressedAndRoundTripsThroughMutateIncoming()
        {
            var body = Payload(10 * 1024);
            var headers = new Dictionary<string, string>();
            var outgoing = Outgoing(body, headers);

            await _sut.MutateOutgoing(outgoing);

            headers["IWasCompressed"].Should().Be("true");
            outgoing.OutgoingBody.Length.Should().BeLessThan(body.Length);
            using (var unzip = new GZipStream(new MemoryStream(outgoing.OutgoingBody), CompressionMode.Decompress))
            using (var result = new MemoryStream())
            {
                unzip.CopyTo(result);
                result.ToArray().Should().Equal(body);
            }

            outgoing.OutgoingBody.IsZipped().Should().BeTrue();
            {
                var incoming = new MutateIncomingTransportMessageContext(outgoing.OutgoingBody, new Dictionary<string, string>(headers));
                await _sut.MutateIncoming(incoming);

                incoming.Body.Should().Equal(body);
                incoming.Headers.Should().NotContainKey("IWasCompressed");
            }
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task MutateIncoming_GzipWithClassicHeader_IsDecompressed()
        {
            var body = Encoding.UTF8.GetBytes("{\"hello\":\"world\"}");
            byte[] zipped;
            using (var ms = new MemoryStream())
            {
                using (var gz = new GZipStream(ms, CompressionMode.Compress, leaveOpen: true))
                {
                    gz.Write(body, 0, body.Length);
                }

                zipped = ms.ToArray();
            }

            // Force the header bytes to the format recognised by IsZipped (XFL=4, OS=0); these are ignored by the decompressor.
            zipped[8] = 4;
            zipped[9] = 0;
            var headers = new Dictionary<string, string> { { "IWasCompressed", "true" } };
            var context = new MutateIncomingTransportMessageContext(zipped, headers);

            await _sut.MutateIncoming(context);

            context.Body.Should().Equal(body);
            context.Headers.Should().NotContainKey("IWasCompressed");
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task MutateOutgoing_VeryLargeMessage_IsStoredInBlobAndReplacedWithMarker()
        {
            var body = Payload(256 * 1024);
            var headers = new Dictionary<string, string> { { "NServiceBus.MessageId", "msg-1" } };
            var context = Outgoing(body, headers);

            await _sut.MutateOutgoing(context);

            _storage.Verify(s => s.StoreMessageBody("msg-1", body), Times.Once);
            Encoding.ASCII.GetString(context.OutgoingBody).Should().Be("{\"the-body-is-in-blob-storage\":}");
            headers["IAmFcsDataBusMessage"].Should().Be("msg-1");
            headers.Should().NotContainKey("IWasCompressed");
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task MutateIncoming_VeryLargeMessageHeader_LoadsBodyFromStorage()
        {
            var stored = Encoding.UTF8.GetBytes("stored body");
            _storage.Setup(s => s.GetMessageBody("msg-2")).Returns(stored);
            var headers = new Dictionary<string, string> { { "IAmFcsDataBusMessage", "msg-2" }, { "NServiceBus.MessageId", "msg-2" } };
            var context = new MutateIncomingTransportMessageContext(Encoding.ASCII.GetBytes("{\"the-body-is-in-blob-storage\":}"), headers);

            await _sut.MutateIncoming(context);

            context.Body.Should().Equal(stored);
            _logger.Verify(l => l.LogInformation(1, It.Is<string>(s => s.Contains("msg-2")), It.IsAny<object[]>()), Times.Exactly(2));
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task MutateIncoming_PlainMessage_IsLeftUnchanged()
        {
            var body = Encoding.UTF8.GetBytes("{\"plain\":true}");
            var context = new MutateIncomingTransportMessageContext(body, new Dictionary<string, string>());

            await _sut.MutateIncoming(context);

            context.Body.Should().Equal(body);
            _storage.VerifyNoOtherCalls();
        }

        [TestMethod, TestCategory("UnitTest")]
        public void MutateIncoming_CorruptGzip_LogsAndRethrows()
        {
            var corrupt = new byte[] { 0x1f, 0x8b, 8, 0, 0, 0, 0, 0, 4, 0, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF };
            var headers = new Dictionary<string, string> { { "NServiceBus.EnclosedMessageTypes", "My.Message" } };
            var context = new MutateIncomingTransportMessageContext(corrupt, headers);

            Func<Task> act = () => _sut.MutateIncoming(context);

            act.Should().Throw<Exception>();
            _logger.Verify(l => l.LogError(1, It.Is<string>(s => s.StartsWith("TransportMessageCompressionMutator") && s.Contains("My.Message")), It.IsAny<object[]>()), Times.Once);
        }
    }

    [TestClass]
    public class CovCustomErrorHandlingBehaviorTests
    {
        private Mock<ILogger> _logger;
        private CustomErrorHandlingBehavior _sut;

        [TestInitialize]
        public void Setup()
        {
            _logger = new Mock<ILogger>();
            _sut = new CustomErrorHandlingBehavior(_logger.Object);
        }

        [TestMethod, TestCategory("UnitTest")]
        public async Task Invoke_NextSucceeds_DoesNotLog()
        {
            var called = false;

            await _sut.Invoke(Mock.Of<ITransportReceiveContext>(), () => { called = true; return Task.CompletedTask; });

            called.Should().BeTrue();
            _logger.VerifyNoOtherCalls();
        }

        [TestMethod, TestCategory("UnitTest")]
        public void Invoke_NextThrowsWithInner_LogsBothAndRethrows()
        {
            var ex = new InvalidOperationException("outer problem", new ArgumentException("root cause"));

            Func<Task> act = () => _sut.Invoke(Mock.Of<ITransportReceiveContext>(), () => throw ex);

            act.Should().Throw<InvalidOperationException>().Which.Should().BeSameAs(ex);
            _logger.Verify(l => l.LogError(1, It.Is<string>(s =>
                s.StartsWith("Exception caught by NSB 7: Error: outer problem") &&
                s.Contains("-----") &&
                s.Contains("Error: root cause")), It.IsAny<object[]>()), Times.Once);
        }

        [TestMethod, TestCategory("UnitTest")]
        public void Invoke_ValidationException_LogsValidationErrors()
        {
            Func<Task> act = () => _sut.Invoke(Mock.Of<ITransportReceiveContext>(), () => throw new ValidationException("field X is required"));

            act.Should().Throw<ValidationException>();
            _logger.Verify(l => l.LogError(1, It.Is<string>(s =>
                s.Contains("Validation errors: field X is required") && !s.Contains("-----")), It.IsAny<object[]>()), Times.Once);
        }
    }

    [TestClass]
    public class CovNsbLoggerTests
    {
        private Mock<ILogger> _logger;
        private NsbLogger _sut;

        [TestInitialize]
        public void Setup()
        {
            _logger = new Mock<ILogger>();
            _sut = new NsbLogger(_logger.Object);
        }

        [TestMethod, TestCategory("UnitTest")]
        public void LevelFlags_DelegateToUnderlyingLogger()
        {
            _logger.Setup(l => l.IsVerboseEnabled()).Returns(true);
            _logger.Setup(l => l.IsErrorEnabled()).Returns(false);
            _logger.Setup(l => l.IsCriticalEnabled()).Returns(true);
            _logger.Setup(l => l.IsInformationEnabled()).Returns(false);
            _logger.Setup(l => l.IsWarningEnabled()).Returns(true);

            _sut.IsDebugEnabled.Should().BeTrue();
            _sut.IsErrorEnabled.Should().BeFalse();
            _sut.IsFatalEnabled.Should().BeTrue();
            _sut.IsInfoEnabled.Should().BeFalse();
            _sut.IsWarnEnabled.Should().BeTrue();
        }

        [TestMethod, TestCategory("UnitTest")]
        public void LogMethods_MapToCorrespondingLoggerLevels()
        {
            var ex = new Exception("e");
            var args = new object[] { 1 };

            _sut.Debug("d1", ex);
            _sut.Debug("d2");
            _sut.DebugFormat("d3 {0}", args);
            _sut.Error("e1", ex);
            _sut.Error("e2");
            _sut.ErrorFormat("e3 {0}", args);
            _sut.Fatal("f1", ex);
            _sut.Fatal("f2");
            _sut.FatalFormat("f3 {0}", args);
            _sut.Info("i1", ex);
            _sut.Info("i2");
            _sut.InfoFormat("i3 {0}", args);
            _sut.Warn("w1", ex);
            _sut.Warn("w2");
            _sut.WarnFormat("w3 {0}", args);

            _logger.Verify(l => l.LogVerbose(ex, "d1"));
            _logger.Verify(l => l.LogVerbose("d2"));
            _logger.Verify(l => l.LogVerbose("d3 {0}", args));
            _logger.Verify(l => l.LogError(1, ex, "e1"));
            _logger.Verify(l => l.LogError(1, "e2"));
            _logger.Verify(l => l.LogError(1, "e3 {0}", args));
            _logger.Verify(l => l.LogCritical(1, ex, "f1"));
            _logger.Verify(l => l.LogCritical(1, "f2"));
            _logger.Verify(l => l.LogCritical(1, "f3 {0}", args));
            _logger.Verify(l => l.LogInformation(ex, "i1"));
            _logger.Verify(l => l.LogInformation("i2"));
            _logger.Verify(l => l.LogInformation("i3 {0}", args));
            _logger.Verify(l => l.LogWarning(ex, "w1"));
            _logger.Verify(l => l.LogWarning("w2"));
            _logger.Verify(l => l.LogWarning("w3 {0}", args));
        }
    }
}
