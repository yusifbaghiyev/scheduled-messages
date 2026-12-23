using Microsoft.EntityFrameworkCore;

namespace ScheduledMessages.Persistence;

public static class PostgresErrors
{
    // SaveChanges found that a row it meant to change is no longer as it was read
    public static bool IsConcurrencyConflict(Exception ex) => ex is DbUpdateConcurrencyException;
}
