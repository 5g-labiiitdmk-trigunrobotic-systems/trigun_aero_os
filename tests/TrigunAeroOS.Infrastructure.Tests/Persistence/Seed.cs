using TrigunAeroOS.Application.Abstractions.Persistence;
using TrigunAeroOS.Domain.Users;
using TrigunAeroOS.Domain.Vehicles;
using static TrigunAeroOS.Infrastructure.Tests.Persistence.TestDatabase;

namespace TrigunAeroOS.Infrastructure.Tests.Persistence;

internal static class Seed
{
    public static async Task<User> UserAsync(TestDatabase db, string username = "pilot")
    {
        var user = User.Create(Guid.NewGuid(), username, "Pilot", UserRole.Operator, T0);
        await using var uow = await db.UnitOfWork.BeginAsync(CancellationToken.None);
        await uow.Users.AddAsync(user, CancellationToken.None);
        await uow.CommitAsync(CancellationToken.None);
        return user;
    }

    public static async Task<VehicleProfile> VehicleAsync(TestDatabase db, string name = "Test quad")
    {
        var vehicle = VehicleProfile.Create(Guid.NewGuid(), name, "Quadcopter", null, T0);
        await using var uow = await db.UnitOfWork.BeginAsync(CancellationToken.None);
        await uow.Vehicles.AddAsync(vehicle, CancellationToken.None);
        await uow.CommitAsync(CancellationToken.None);
        return vehicle;
    }

    public static async Task<T> ReadAsync<T>(TestDatabase db, Func<IUnitOfWork, Task<T>> read)
    {
        await using var uow = await db.UnitOfWork.BeginAsync(CancellationToken.None);
        return await read(uow);
    }
}
