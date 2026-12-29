using System.Collections;
using CommonTool.DependencyInjection;
using CommonTool.Options;
using CommonTool.Services;
using IBM.WMQ;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using MsOptions = Microsoft.Extensions.Options.Options;

namespace CommonTool.Tests;

internal sealed class MqUploadServiceTests
{
    private sealed class FakeMqQueueSession(Action<string>? onPut = null) : IMqQueueSession
    {
        public List<string> SentMessages { get; } = [];
        public bool Closed { get; private set; }
        public bool Disconnected { get; private set; }

        public void PutString(string message)
        {
            onPut?.Invoke(message);
            SentMessages.Add(message);
        }

        public void Close() => Closed = true;

        public void Disconnect() => Disconnected = true;
    }

    [Test]
    public void IbmMqOptions_BindsFromConfigurationIncludingOptionalCredentials()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"commontool-mqcfg-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            File.WriteAllText(
                Path.Combine(tempDir, "appsettings.json"),
                """
                {
                  "IbmMq": {
                    "HostName": "mq.internal",
                    "Port": 1415,
                    "Channel": "DEV.APP.SVRCONN",
                    "QueueManagerName": "QM1",
                    "QueueName": "DEV.QUEUE.1",
                    "UserId": "appuser",
                    "Password": "super-secret-value"
                  }
                }
                """);

            var config = ServiceCollectionExtensions.BuildConfiguration(tempDir);
            var services = new ServiceCollection();
            services.AddCommonToolServices(config, Path.Combine(tempDir, "test.db"));

            using var provider = services.BuildServiceProvider();
            var opts = provider.GetRequiredService<IOptions<IbmMqOptions>>().Value;

            Assert.Equal("mq.internal", opts.HostName);
            Assert.Equal(1415, opts.Port);
            Assert.Equal("DEV.APP.SVRCONN", opts.Channel);
            Assert.Equal("QM1", opts.QueueManagerName);
            Assert.Equal("DEV.QUEUE.1", opts.QueueName);
            Assert.Equal("appuser", opts.UserId);
            Assert.Equal("super-secret-value", opts.Password);
            Assert.NotNull(provider.GetRequiredService<IMqUploadService>());
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Test]
    public async Task MqUploadService_ValidatesMissingConfigAndMissingFileWithoutConnecting()
    {
        int connectCalls = 0;
        IMqQueueSession Factory(string qm, string q, Hashtable props)
        {
            connectCalls++;
            return new FakeMqQueueSession();
        }

        var tempFile = Path.Combine(Path.GetTempPath(), $"commontool-mq-{Guid.NewGuid():N}.txt");
        File.WriteAllText(tempFile, "line1\n");

        try
        {
            // Missing HostName
            var svcNoHost = new MqUploadService(
                MsOptions.Create(new IbmMqOptions { HostName = "", Port = 1414, Channel = "CH1" }),
                Factory);
            var r1 = await svcNoHost.UploadFileAsync(new MqUploadRequest(tempFile, "QM1", "Q1"));
            Assert.False(r1.Success);

            // Missing Channel
            var svcNoChannel = new MqUploadService(
                MsOptions.Create(new IbmMqOptions { HostName = "localhost", Port = 1414, Channel = "" }),
                Factory);
            var r2 = await svcNoChannel.UploadFileAsync(new MqUploadRequest(tempFile, "QM1", "Q1"));
            Assert.False(r2.Success);

            // Missing QueueManagerName / QueueName / Missing File
            var svcValid = new MqUploadService(
                MsOptions.Create(new IbmMqOptions { HostName = "localhost", Port = 1414, Channel = "CH1" }),
                Factory);
            Assert.False((await svcValid.UploadFileAsync(new MqUploadRequest(tempFile, "", "Q1"))).Success);
            Assert.False((await svcValid.UploadFileAsync(new MqUploadRequest(tempFile, "QM1", ""))).Success);
            Assert.False((await svcValid.UploadFileAsync(new MqUploadRequest(tempFile + ".missing", "QM1", "Q1"))).Success);

            Assert.Equal(0, connectCalls);
        }
        finally
        {
            if (File.Exists(tempFile))
                File.Delete(tempFile);
        }
    }

    [Test]
    public async Task MqUploadService_StreamsNonEmptyLinesAndClosesSessionOnSuccess()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"commontool-mq-{Guid.NewGuid():N}.txt");
        File.WriteAllText(tempFile, "msg-1\n   \nmsg-2\n\nmsg-3\n");

        FakeMqQueueSession? createdSession = null;
        string? usedQm = null;
        string? usedQueue = null;

        try
        {
            var svc = new MqUploadService(
                MsOptions.Create(new IbmMqOptions { HostName = "localhost", Port = 1414, Channel = "CH1" }),
                (qm, q, _) =>
                {
                    usedQm = qm;
                    usedQueue = q;
                    createdSession = new FakeMqQueueSession();
                    return createdSession;
                });

            var result = await svc.UploadFileAsync(new MqUploadRequest(tempFile, "QM_OVERRIDE", "Q_OVERRIDE"));

            Assert.True(result.Success, result.Message);
            Assert.Equal(3, result.SentCount);
            Assert.Equal("QM_OVERRIDE", usedQm);
            Assert.Equal("Q_OVERRIDE", usedQueue);
            Assert.NotNull(createdSession);
            Assert.Equal(3, createdSession!.SentMessages.Count);
            Assert.Equal("msg-1", createdSession.SentMessages[0]);
            Assert.Equal("msg-3", createdSession.SentMessages[2]);
            Assert.True(createdSession.Closed);
            Assert.True(createdSession.Disconnected);
        }
        finally
        {
            if (File.Exists(tempFile))
                File.Delete(tempFile);
        }
    }

    [Test]
    public async Task MqUploadService_CancelsBetweenMessagesAndAlwaysClosesSession()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"commontool-mq-{Guid.NewGuid():N}.txt");
        File.WriteAllText(tempFile, "msg-1\nmsg-2\nmsg-3\n");

        using var cts = new CancellationTokenSource();
        FakeMqQueueSession? createdSession = null;

        try
        {
            var svc = new MqUploadService(
                MsOptions.Create(new IbmMqOptions { HostName = "localhost", Port = 1414, Channel = "CH1" }),
                (_, _, _) =>
                {
                    createdSession = new FakeMqQueueSession(_ => cts.Cancel());
                    return createdSession;
                });

            bool threwCancelled = false;
            try
            {
                await svc.UploadFileAsync(new MqUploadRequest(tempFile, "QM1", "Q1"), cts.Token);
            }
            catch (OperationCanceledException)
            {
                threwCancelled = true;
            }

            Assert.True(threwCancelled, "Expected cancellation to propagate as OperationCanceledException.");
            Assert.NotNull(createdSession);
            Assert.Equal(1, createdSession!.SentMessages.Count);
            Assert.True(createdSession.Closed);
            Assert.True(createdSession.Disconnected);
        }
        finally
        {
            if (File.Exists(tempFile))
                File.Delete(tempFile);
        }
    }

    [Test]
    public async Task MqUploadService_BuildConnectionProperties_SetsManagedTcpAndOptionalAuth_AndNeverLeaksPasswordInErrorMessage()
    {
        var noAuthOpts = new IbmMqOptions
        {
            HostName = "mq.host",
            Port = 1414,
            Channel = "DEV.SVRCONN",
            UserId = "",
            Password = "ignored-password"
        };

        var noAuthProps = MqUploadService.BuildConnectionProperties(noAuthOpts);
        Assert.Equal(MQC.TRANSPORT_MQSERIES_MANAGED, noAuthProps[MQC.TRANSPORT_PROPERTY]);
        Assert.Equal("mq.host", noAuthProps[MQC.HOST_NAME_PROPERTY]);
        Assert.Equal(1414, noAuthProps[MQC.PORT_PROPERTY]);
        Assert.Equal("DEV.SVRCONN", noAuthProps[MQC.CHANNEL_PROPERTY]);
        Assert.False(noAuthProps.ContainsKey(MQC.USER_ID_PROPERTY));
        Assert.False(noAuthProps.ContainsKey(MQC.PASSWORD_PROPERTY));

        const string secretPassword = "UltraSecretPassword!987";
        var authOpts = new IbmMqOptions
        {
            HostName = "mq.host",
            Port = 1415,
            Channel = "DEV.SVRCONN",
            UserId = "mqadmin",
            Password = secretPassword
        };

        var authProps = MqUploadService.BuildConnectionProperties(authOpts);
        Assert.Equal("mqadmin", authProps[MQC.USER_ID_PROPERTY]);
        Assert.Equal(secretPassword, authProps[MQC.PASSWORD_PROPERTY]);

        var tempFile = Path.Combine(Path.GetTempPath(), $"commontool-mq-{Guid.NewGuid():N}.txt");
        File.WriteAllText(tempFile, "payload\n");

        try
        {
            var svc = new MqUploadService(
                MsOptions.Create(authOpts),
                (_, _, _) => throw new InvalidOperationException($"Auth failed for password {secretPassword}"));

            var result = await svc.UploadFileAsync(new MqUploadRequest(tempFile, "QM1", "Q1"));

            Assert.False(result.Success);
            Assert.False(result.Message.Contains(secretPassword, StringComparison.Ordinal),
                "Password must never appear in returned error messages.");
        }
        finally
        {
            if (File.Exists(tempFile))
                File.Delete(tempFile);
        }
    }

    [Test]
    public async Task MqUploadService_ErrorMidFile_IncludesPartialSentCountInMessage()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"commontool-mq-mid-{Guid.NewGuid():N}.txt");
        File.WriteAllText(tempFile, "msg-1\nmsg-2\nmsg-3\n");

        try
        {
            int count = 0;
            var svc = new MqUploadService(
                MsOptions.Create(new IbmMqOptions { HostName = "localhost", Port = 1414, Channel = "CH1" }),
                (_, _, _) => new FakeMqQueueSession(_ =>
                {
                    if (++count == 2)
                        throw new InvalidOperationException("Queue full");
                }));

            var result = await svc.UploadFileAsync(new MqUploadRequest(tempFile, "QM1", "Q1"));

            Assert.False(result.Success);
            Assert.Equal(1, result.SentCount);
            Assert.Contains("1 message(s) sent before error", result.Message);
        }
        finally
        {
            if (File.Exists(tempFile))
                File.Delete(tempFile);
        }
    }
}
