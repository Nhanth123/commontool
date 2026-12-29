using System;
using System.Collections;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using CommonTool.Options;
using IBM.WMQ;
using Microsoft.Extensions.Options;
using Serilog;

namespace CommonTool.Services;

internal interface IMqQueueSession
{
    void PutString(string message);
    void Close();
    void Disconnect();
}

public sealed class MqUploadService : IMqUploadService
{
    private readonly IbmMqOptions _options;
    private readonly Func<string, string, Hashtable, IMqQueueSession> _sessionFactory;

    public MqUploadService(IOptions<IbmMqOptions> options)
        : this(options, OpenLiveSession)
    {
    }

    internal MqUploadService(
        IOptions<IbmMqOptions> options,
        Func<string, string, Hashtable, IMqQueueSession> sessionFactory)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options.Value ?? throw new ArgumentNullException(nameof(options));
        _sessionFactory = sessionFactory ?? throw new ArgumentNullException(nameof(sessionFactory));
    }

    internal static Hashtable BuildConnectionProperties(IbmMqOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var properties = new Hashtable
        {
            [MQC.TRANSPORT_PROPERTY] = MQC.TRANSPORT_MQSERIES_MANAGED,
            [MQC.HOST_NAME_PROPERTY] = options.HostName.Trim(),
            [MQC.PORT_PROPERTY] = options.Port,
            [MQC.CHANNEL_PROPERTY] = options.Channel.Trim()
        };

        if (!string.IsNullOrWhiteSpace(options.UserId))
        {
            properties[MQC.USER_ID_PROPERTY] = options.UserId.Trim();
            properties[MQC.PASSWORD_PROPERTY] = options.Password ?? string.Empty;
        }

        return properties;
    }

    public Task<MqUploadResult> UploadFileAsync(MqUploadRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var hostName = _options.HostName?.Trim();
        var channel = _options.Channel?.Trim();
        var queueManagerName = request.QueueManagerName?.Trim();
        var queueName = request.QueueName?.Trim();
        var filePath = request.FilePath?.Trim();

        if (string.IsNullOrWhiteSpace(hostName))
            return Task.FromResult(new MqUploadResult(false, "IBM MQ HostName is not configured in appsettings.json."));

        if (_options.Port <= 0)
            return Task.FromResult(new MqUploadResult(false, "IBM MQ Port must be greater than 0 in appsettings.json."));

        if (string.IsNullOrWhiteSpace(channel))
            return Task.FromResult(new MqUploadResult(false, "IBM MQ Channel is not configured in appsettings.json."));

        if (string.IsNullOrWhiteSpace(queueManagerName))
            return Task.FromResult(new MqUploadResult(false, "Queue Manager Name is required."));

        if (string.IsNullOrWhiteSpace(queueName))
            return Task.FromResult(new MqUploadResult(false, "Queue Name is required."));

        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            return Task.FromResult(new MqUploadResult(false, $"Message file not found: {filePath}"));

        return Task.Run(() =>
        {
            IMqQueueSession? session = null;
            int messageCount = 0;

            try
            {
                cancellationToken.ThrowIfCancellationRequested();

                var connectionProperties = BuildConnectionProperties(_options);
                Log.Information("Connecting to IBM MQ {Host}:{Port} ({Channel}) QM={QueueManager} Queue={Queue}",
                    hostName, _options.Port, channel, queueManagerName, queueName);

                session = _sessionFactory(queueManagerName, queueName, connectionProperties);

                foreach (var line in File.ReadLines(filePath))
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    if (string.IsNullOrWhiteSpace(line))
                        continue;

                    session.PutString(line);
                    messageCount++;
                }

                Log.Information("Sent {Count} message(s) to {QueueManager}/{Queue}", messageCount, queueManagerName, queueName);
                return new MqUploadResult(true, $"Successfully sent {messageCount} message(s) to '{queueName}'.", messageCount);
            }
            catch (OperationCanceledException)
            {
                Log.Information("MQ upload cancelled after {Count} message(s) to {QueueManager}/{Queue}", messageCount, queueManagerName, queueName);
                throw new MqUploadCancelledException(messageCount, cancellationToken);
            }
            catch (MQException mqEx)
            {
                Log.Warning("IBM MQ error on {QueueManager}/{Queue}: ReasonCode={ReasonCode}, CompCode={CompCode}, SentCount={Count}",
                    queueManagerName, queueName, mqEx.ReasonCode, mqEx.CompCode, messageCount);
                return new MqUploadResult(
                    false,
                    $"MQ Error: Reason Code {mqEx.ReasonCode}, Comp Code {mqEx.CompCode}.{FormatPartialSuffix(messageCount)}",
                    messageCount);
            }
            catch (Exception ex)
            {
                var safeMessage = RedactSecret(ex.Message, _options.Password);
                Log.Warning("MQ upload error on {QueueManager}/{Queue}: {Message} (SentCount={Count})",
                    queueManagerName, queueName, safeMessage, messageCount);
                return new MqUploadResult(
                    false,
                    $"Upload error: {safeMessage}{FormatPartialSuffix(messageCount)}",
                    messageCount);
            }
            finally
            {
                if (session is not null)
                {
                    try
                    {
                        session.Close();
                    }
                    catch (Exception ex)
                    {
                        Log.Warning("Error closing MQ queue: {Message}", RedactSecret(ex.Message, _options.Password));
                    }

                    try
                    {
                        session.Disconnect();
                    }
                    catch (Exception ex)
                    {
                        Log.Warning("Error disconnecting MQ queue manager: {Message}", RedactSecret(ex.Message, _options.Password));
                    }
                }
            }
        }, cancellationToken);
    }

    private static string FormatPartialSuffix(int sentCount)
        => sentCount > 0 ? $" ({sentCount} message(s) sent before error.)" : string.Empty;

    private static string RedactSecret(string? message, string? secret)
    {
        if (string.IsNullOrEmpty(message))
            return "Unknown error.";

        if (!string.IsNullOrEmpty(secret))
            return message.Replace(secret, "***", StringComparison.Ordinal);

        return message;
    }

    private static IMqQueueSession OpenLiveSession(string queueManagerName, string queueName, Hashtable connectionProperties)
    {
        MQQueueManager? queueManager = null;
        MQQueue? queue = null;

        try
        {
            queueManager = new MQQueueManager(queueManagerName, connectionProperties);
            int openOptions = MQC.MQOO_OUTPUT | MQC.MQOO_FAIL_IF_QUIESCING;
            queue = queueManager.AccessQueue(queueName, openOptions);
            return new IbmMqQueueSession(queueManager, queue);
        }
        catch
        {
            try { queue?.Close(); } catch { }
            try { queueManager?.Disconnect(); } catch { }
            throw;
        }
    }

    private sealed class IbmMqQueueSession(MQQueueManager queueManager, MQQueue queue) : IMqQueueSession
    {
        public void PutString(string message)
        {
            var mqMessage = new MQMessage
            {
                Format = MQC.MQFMT_STRING
            };
            mqMessage.WriteString(message);
            queue.Put(mqMessage, new MQPutMessageOptions());
        }

        public void Close() => queue.Close();

        public void Disconnect() => queueManager.Disconnect();
    }
}
