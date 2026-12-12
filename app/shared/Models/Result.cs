namespace PulseCheck.Shared.Models;

public sealed class Result
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TargetId { get; set; } = Guid.NewGuid();
    public DateTime CheckedAt { get; set; } = DateTime.UtcNow;
    public uint StatusCode { get; set; } = 0;
    public uint LatencyMilliseconds { get; set; } = 0;
    public bool Success { get; set; } = false;
    public string? ErrorMessage { get; set; } = null;
}