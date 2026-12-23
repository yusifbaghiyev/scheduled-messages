namespace ScheduledMessages.Domain;

public abstract class Entity
{
    protected Entity()
    {
        Id = Guid.CreateVersion7();
        CreatedAtUtc = DateTime.UtcNow;
        UpdatedAtUtc = DateTime.UtcNow;
    }

    // Assigned once, by the constructor. EF Core sets a private setter without trouble
    public Guid Id { get; private set; }

    public DateTime CreatedAtUtc { get; protected set; }

    public DateTime UpdatedAtUtc { get; protected set; }

    public void UpdateTimestamp() => UpdatedAtUtc = DateTime.UtcNow;
}
