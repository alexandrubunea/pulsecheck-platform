namespace PulseCheck.Shared.Models;

public sealed class Target
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = String.Empty;
    public string Url { get; set; } = String.Empty;
    public uint IntervalSeconds { get; set; } = 0;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? LastCheckedAt { get; set; } = null;
}