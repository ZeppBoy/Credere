using Credere.Core.Rates;
using Credere.Core.Results;
using Credere.Core.Schedules;
using Credere.Modules.Servicing.Application;
using Credere.Modules.Servicing.Application.Commands;
using Credere.Modules.Servicing.Application.Commands.AccrueInterest;
using Credere.Modules.Servicing.Application.Commands.Activate;
using Credere.Modules.Servicing.Application.Commands.ApplyAging;
using Credere.Modules.Servicing.Application.Commands.Disburse;
using Credere.Modules.Servicing.Application.Commands.ExecutePayoff;
using Credere.Modules.Servicing.Application.Commands.RecordPayment;
using Credere.Modules.Servicing.Application.Commands.Recover;
using Credere.Modules.Servicing.Application.Commands.RegisterDisbursementIntent;
using Credere.Modules.Servicing.Application.Commands.Restructure;
using Credere.Modules.Servicing.Application.Commands.WriteOff;
using Credere.Modules.Servicing.Application.Queries.GetLoan;
using Credere.Modules.Servicing.Application.Queries.GetLoanTimeline;
using Credere.Modules.Servicing.Application.Queries.ListDisbursementIntents;
using Credere.Modules.Servicing.Application.Queries.ListLoans;
using Credere.Modules.Servicing.Application.Queries.QuotePayoff;
using Credere.Modules.Servicing.Contracts;
using Credere.Modules.Servicing.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;

namespace Credere.Modules.Servicing;

/// <summary>DI extension methods for the Servicing module.</summary>
public static class ServicingModuleExtensions
{
    /// <summary>Registers the Servicing facade, application slices and persistence.</summary>
    /// <param name="services">The host's service collection, which supplies an <see cref="IClock"/> for persistence.</param>
    /// <param name="configuration">Host settings for <c>ConnectionStrings:SqlServer</c> and <c>Servicing</c>.</param>
    /// <returns>The same service collection.</returns>
    public static IServiceCollection AddServicingModule(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddDbContext<ServicingDbContext>(builder => ServicingPersistence.Configure(
            builder, configuration.GetConnectionString("SqlServer")
                ?? throw new InvalidOperationException("Servicing requires ConnectionStrings:SqlServer.")));
        services.AddScoped(provider => new ServicingRepository(
            provider.GetRequiredService<ServicingDbContext>(), provider.GetRequiredService<IClock>()));
        services.AddScoped<ServicingReader>();

        services.TryAddSingleton<IInterestCalculator, InterestCalculator>();
        services.AddSingleton(new ServicingOptions(configuration));
        services.AddSingleton<ServicingCommandRunner>();
        services.AddSingleton<LoanCommandHandler>();
        services.AddTransient<RegisterDisbursementIntentHandler>();
        services.AddTransient<DisburseHandler>();
        services.AddTransient<ActivateHandler>();
        services.AddTransient<AccrueInterestHandler>();
        services.AddTransient<RecordPaymentHandler>();
        services.AddTransient<ApplyAgingHandler>();
        services.AddTransient<ExecutePayoffHandler>();
        services.AddTransient<WriteOffHandler>();
        services.AddTransient<RestructureHandler>();
        services.AddTransient<RecoverHandler>();
        services.AddScoped<ListLoansHandler>();
        services.AddScoped<ListDisbursementIntentsHandler>();
        services.AddScoped<GetLoanTimelineHandler>();
        services.AddScoped<QuotePayoffHandler>();
        services.AddSingleton<IServicingModule, ServicingModule>();
        return services;
    }
}
