using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace SARIFF.Infrastructure.Data;

/// <summary>
/// Stops two people overwriting the same balance: PostgreSQL's own row version (the system
/// column xmin) must still be the one that was read, or the save fails and is tried again.
/// The PostgreSQL package had this built in until version 9; .NET 10's removed it (24 Dec 2026).
/// The mapping is the same one the migrations record, so no migration is needed.
/// </summary>
internal static class RowGuard
{
    public static EntityTypeBuilder<T> GuardRow<T>(this EntityTypeBuilder<T> entity) where T : class
    {
        entity.Property<uint>("xmin").HasColumnName("xmin").HasColumnType("xid").ValueGeneratedOnAddOrUpdate().IsConcurrencyToken();
        return entity;
    }
}
