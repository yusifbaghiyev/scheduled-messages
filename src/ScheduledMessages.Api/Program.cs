using Microsoft.EntityFrameworkCore;
using ScheduledMessages;
using ScheduledMessages.Api;
using ScheduledMessages.Persistence;
using ScheduledMessages.Worker;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("Postgres")
    ?? throw new InvalidOperationException("ConnectionStrings:Postgres is not set");

builder.Services.AddControllers();
builder.Services.AddScheduledMessages(connectionString);
builder.Services.AddHostedService<SchedulingWorker>();

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var context = scope.ServiceProvider.GetRequiredService<SchedulingDbContext>();
    await context.Database.MigrateAsync();
    await DemoData.SeedAsync(context);
}

app.MapControllers();
app.Run();
