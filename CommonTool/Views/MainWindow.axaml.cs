using System;
using System.Collections;
using System.IO;
using Avalonia.Controls;
using Avalonia.Interactivity;
using IBM.WMQ;
using Serilog;

namespace CommonTool.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
    }

    private readonly Hashtable? _connectionProperties = null;
    private readonly string? _queueManagerName = null;
    private readonly string? _queueName = null;

    public void OnClick(object sender, RoutedEventArgs args)
    {
        SendMessage(string.Empty);
    }

    private void AppAbout_OnClick(object? sender, System.EventArgs args)
    {
    }

    private void AppPreferences_OnClick(object? sender, System.EventArgs args)
    {
    }

    private void UploadMessageToQueue()
    {
    }

    public void SendMessage(string filePath)
    {
        if (!File.Exists(filePath))
        {
            Log.Warning($"File not found: {filePath}");
            return;
        }

        MQQueueManager? queueManager = null;
        MQQueue? queue = null;

        try
        {
            Log.Information($"Connecting to {_queueManagerName}...");
            queueManager = new MQQueueManager(_queueManagerName, _connectionProperties);

            int openOptions = MQC.MQOO_OUTPUT | MQC.MQOO_FAIL_IF_QUIESCING;
            queue = queueManager.AccessQueue(_queueName, openOptions);

            int messageCount = 0;

            // ReadLines streams the file, which prevents memory spikes on massive files
            foreach (var line in File.ReadLines(filePath))
            {
                if (string.IsNullOrWhiteSpace(line)) continue;

                var mqMessage = new MQMessage
                {
                    Format = MQC.MQFMT_STRING
                };
                mqMessage.WriteString(line);

                var putOptions = new MQPutMessageOptions();
                queue.Put(mqMessage, putOptions);

                messageCount++;
            }

            Log.Information($"Successfully sent {messageCount} messages to {_queueName}.");
        }
        catch (MQException mqEx)
        {
            Log.Warning($"MQ Error: Reason Code {mqEx.ReasonCode}, Comp Code {mqEx.CompCode}");
        }
        catch (Exception ex)
        {
            Log.Warning($"Application Error: {ex.Message}");
        }
        finally
        {
            // Always ensure the queue and manager are explicitly closed
            queue?.Close();
            queueManager?.Disconnect();
        }
    }
}
