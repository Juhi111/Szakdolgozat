using System;
using SqlPlanVisualizer.Core.Models.Database;

namespace SqlPlanVisualizer.Desktop.Services
{
    /// <summary>
    /// Az alkalmazás futása alatt tárolja a kiválasztott kapcsolat adatait.
    /// </summary>
    public sealed class DatabaseSession
    {
        private DatabaseConnectionOptions? _options;
        private string? _password;

        public bool HasConfiguration => _options is not null;
        public long Version { get; private set; }

        /// <summary>A sikeresen ellenőrzött kapcsolat másolatát és jelszavát memóriában rögzíti; a verzióváltás érvényteleníti a korábbi kéréseket.</summary>
        public void Set(DatabaseConnectionOptions options, string password)
        {
            ArgumentNullException.ThrowIfNull(options);
            ArgumentNullException.ThrowIfNull(password);

            _options = options.Copy();
            _password = password;
            Version++;
        }

        /// <summary>Másolatot ad a kapcsolatbeállításokról, így egy futó művelet adatait nem módosíthatja a szerkesztő.</summary>
        public (DatabaseConnectionOptions Options, string Password) GetConnectionDetails()
        {
            if (_options is null || _password is null)
            {
                throw new InvalidOperationException("Nincs beállított adatbázis-kapcsolat.");
            }

            return (_options.Copy(), _password);
        }

        /// <summary>Elfelejti a munkamenet kapcsolatát és jelszavát; a mentett profilokat nem törli.</summary>
        public void Clear()
        {
            _options = null;
            _password = null;
            Version++;
        }
    }
}
