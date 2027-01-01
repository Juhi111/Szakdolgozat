using SqlPlanVisualizer.Core.Models.Database;

namespace SqlPlanVisualizer.Core.Interfaces
{
    public interface IDatabaseConnectionProfileService
    {
        /// <summary>A mentett kapcsolati profilokat olvassa vissza; a jelszó nem része a profilnak.</summary>
        Task<List<DatabaseConnectionProfile>> LoadAsync();
        /// <summary>Az azonosító alapján létrehozza vagy frissíti a helyi kapcsolati profilt.</summary>
        Task SaveAsync(DatabaseConnectionProfile profile);
        /// <summary>A megadott azonosítójú helyi profilt törli, az adatbázist nem érinti.</summary>
        Task DeleteAsync(Guid id);
    }
}
