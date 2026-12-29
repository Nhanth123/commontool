namespace CommonTool.Options;

public sealed class IbmMqOptions
{
    public const string SectionName = "IbmMq";

    public string HostName { get; set; } = string.Empty;

    public int Port { get; set; } = 1414;

    public string Channel { get; set; } = string.Empty;

    public string QueueManagerName { get; set; } = string.Empty;

    public string QueueName { get; set; } = string.Empty;

    public string UserId { get; set; } = string.Empty;

    public string Password { get; set; } = string.Empty;
}
