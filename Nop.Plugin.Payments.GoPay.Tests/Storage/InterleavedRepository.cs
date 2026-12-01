using System.Linq.Expressions;
using Moq;
using Nop.Core;
using Nop.Data;

namespace Nop.Plugin.Payments.GoPay.Tests.Storage;

/// <summary>
/// A repository over the real one that lets a test act as "another request" at an exact moment:
/// right before an insert or right before a delete by a condition reaches the database.
/// The test database has one connection, so calls cannot really run in parallel there; with this the orders
/// in which two requests can interleave are played one by one, each time the same way.
/// Only the members the storage services use are available; any other call fails the test
/// </summary>
public class InterleavedRepository<TEntity> where TEntity : BaseEntity
{
    private readonly Mock<IRepository<TEntity>> _mock = new(MockBehavior.Strict);

    public InterleavedRepository(IRepository<TEntity> repository)
    {
        _mock.SetupGet(mock => mock.Table).Returns(() => repository.Table);

        _mock.Setup(mock => mock.InsertAsync(It.IsAny<TEntity>(), It.IsAny<bool>()))
            .Returns(async (TEntity entity, bool publishEvent) =>
            {
                Inserts++;
                if (BeforeInsert is not null)
                    await BeforeInsert();

                await repository.InsertAsync(entity, publishEvent);
            });

        _mock.Setup(mock => mock.UpdateAsync(It.IsAny<TEntity>(), It.IsAny<bool>()))
            .Returns((TEntity entity, bool publishEvent) => repository.UpdateAsync(entity, publishEvent));

        _mock.Setup(mock => mock.DeleteAsync(It.IsAny<Expression<Func<TEntity, bool>>>()))
            .Returns(async (Expression<Func<TEntity, bool>> predicate) =>
            {
                Deletes++;
                if (BeforeDelete is not null)
                    await BeforeDelete();

                return await repository.DeleteAsync(predicate);
            });
    }

    /// <summary>
    /// Gets the repository to build a service with
    /// </summary>
    public IRepository<TEntity> Object => _mock.Object;

    /// <summary>
    /// Gets or sets what happens right before every insert; an exception thrown here is the failure of that insert
    /// </summary>
    public Func<Task> BeforeInsert { get; set; }

    /// <summary>
    /// Gets or sets what happens right before every delete by a condition; an exception thrown here is the failure of that delete
    /// </summary>
    public Func<Task> BeforeDelete { get; set; }

    /// <summary>
    /// Gets the number of inserts tried
    /// </summary>
    public int Inserts { get; private set; }

    /// <summary>
    /// Gets the number of deletes by a condition tried
    /// </summary>
    public int Deletes { get; private set; }

    /// <summary>
    /// Run the action right before the next insert only
    /// </summary>
    public void BeforeNextInsert(Func<Task> action)
    {
        BeforeInsert = async () =>
        {
            BeforeInsert = null;
            await action();
        };
    }

    /// <summary>
    /// Run the action right before the next delete by a condition only
    /// </summary>
    public void BeforeNextDelete(Func<Task> action)
    {
        BeforeDelete = async () =>
        {
            BeforeDelete = null;
            await action();
        };
    }
}
