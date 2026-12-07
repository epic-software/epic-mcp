using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace Epic.ContractTests;

/// <summary>
/// Drops one successful commit acknowledgement on a context owned by an individual test.
/// </summary>
internal sealed class LostSqliteCommitAcknowledgement : DbTransactionInterceptor
{
    private bool _armed;

    /// <summary>
    /// Attaches to the runtime factory without exposing the adapter's internal context.
    /// </summary>
    internal void AttachTo(IServiceCollection services) => AttachTo(services, this);

    /// <summary>
    /// Attaches test interceptors to the one module context registered in the fixture.
    /// </summary>
    internal static void AttachTo(IServiceCollection services, IInterceptor interceptor)
    {
        Type context = services.Select(descriptor => descriptor.ServiceType)
            .Single(type => type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IDbContextFactory<>))
            .GenericTypeArguments[0];
        typeof(LostSqliteCommitAcknowledgement).GetMethod(nameof(Attach),
            System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!
            .MakeGenericMethod(context).Invoke(null, [services, interceptor]);
    }

    /// <summary>
    /// Drops the next commit result after test setup has committed.
    /// </summary>
    internal void Arm() => _armed = true;

    /// <inheritdoc />
    public override void TransactionCommitted(DbTransaction transaction, TransactionEndEventData eventData)
    {
        if (_armed)
        {
            _armed = false;
            throw new IOException("The test caller lost the SQLite commit acknowledgement.");
        }
    }

    private static void Attach<TContext>(IServiceCollection services, IInterceptor interceptor) where TContext : DbContext =>
        services.ConfigureDbContext<TContext>(options => options.AddInterceptors(interceptor));
}
