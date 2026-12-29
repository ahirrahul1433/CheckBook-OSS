using System;
using System.Linq;
using CheckBook.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Xunit;

namespace CheckBook.Tests.Unit.Security
{
    public class ModelSnapshotSyncTests
    {
        [Fact]
        public void ApplicationDbContext_HasZeroPendingModelChanges()
        {
            var options = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseNpgsql("Host=localhost;Port=5432;Database=checkbook_db_test;Username=postgres;Password=dummy")
                .Options;

            using var db = new ApplicationDbContext(options, new CheckBook.Infrastructure.Authentication.ExecutionContextImpl());

            var migrationsAssembly = db.GetService<IMigrationsAssembly>();
            var modelDiffer = db.GetService<IMigrationsModelDiffer>();
            var designTimeModel = db.GetService<IDesignTimeModel>();
            var runtimeInit = db.GetService<IModelRuntimeInitializer>();

            var snapshotModel = migrationsAssembly.ModelSnapshot?.Model;
            Assert.NotNull(snapshotModel);

            var sourceModel = runtimeInit.Initialize(snapshotModel!).GetRelationalModel();
            var targetModel = designTimeModel.Model.GetRelationalModel();
            var diffs = modelDiffer.GetDifferences(sourceModel, targetModel);

            var details = string.Join(Environment.NewLine, diffs.Select(d => d switch
            {
                AddColumnOperation ac => $"AddColumn: {ac.Table}.{ac.Name} ({ac.ClrType.Name}, {ac.ColumnType}, maxLen={ac.MaxLength}, nullable={ac.IsNullable})",
                DropColumnOperation dc => $"DropColumn: {dc.Table}.{dc.Name}",
                AlterColumnOperation alc => $"AlterColumn: {alc.Table}.{alc.Name} (new: {alc.ClrType.Name}, {alc.ColumnType}, maxLen={alc.MaxLength}, prec={alc.Precision},{alc.Scale}, nullable={alc.IsNullable}; old: {alc.OldColumn.ClrType.Name}, {alc.OldColumn.ColumnType}, maxLen={alc.OldColumn.MaxLength}, prec={alc.OldColumn.Precision},{alc.OldColumn.Scale}, nullable={alc.OldColumn.IsNullable})",
                CreateIndexOperation ci => $"CreateIndex: {ci.Table}.{ci.Name} ({string.Join(",", ci.Columns)}) filter={ci.Filter}",
                DropIndexOperation di => $"DropIndex: {di.Table}.{di.Name}",
                _ => d.GetType().Name
            }));

            Assert.True(diffs.Count == 0, $"Pending model diffs ({diffs.Count}):{Environment.NewLine}{details}");
            Assert.False(db.Database.HasPendingModelChanges());
        }
    }
}
