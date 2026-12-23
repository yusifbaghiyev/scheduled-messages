using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using ScheduledMessages.Application;
using ScheduledMessages.Persistence;
using ScheduledMessages.StandIns;

namespace ScheduledMessages;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddScheduledMessages(this IServiceCollection services, string connectionString)
    {
        services.AddDbContext<SchedulingDbContext>(options => options.UseNpgsql(connectionString));
        services.AddScoped<ISchedulingRepository, SchedulingRepository>();
        services.TryAddSingleton(TimeProvider.System);

        services.AddScoped<IValidator<ScheduleMessageCommand>, ScheduleMessageCommandValidator>();
        services.AddScoped<IValidator<RescheduleMessageCommand>, RescheduleMessageCommandValidator>();
        services.AddScoped<IValidator<SetMessageReminderCommand>, SetMessageReminderCommandValidator>();
        services.AddScoped<ScheduleMessageCommandHandler>();
        services.AddScoped<RescheduleMessageCommandHandler>();
        services.AddScoped<CancelScheduledMessageCommandHandler>();
        services.AddScoped<SetMessageReminderCommandHandler>();
        services.AddScoped<RemoveMessageReminderCommandHandler>();
        services.AddScoped<GetSchedulingStateQueryHandler>();

        // The rest of the messaging system, replaced by small stand-ins
        services.AddScoped<IChannelDirectory, ChannelDirectory>();
        services.AddScoped<IMessageSender, TableMessageSender>();
        services.AddScoped<IReminderNotifier, LogReminderNotifier>();
        return services;
    }
}
