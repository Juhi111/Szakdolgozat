using CommunityToolkit.Mvvm.ComponentModel;
using SqlPlanVisualizer.Infrastructure.Diagnostics;
using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Desktop.Services;
using System.Collections.ObjectModel;
using System.IO;
using System.Text.Json;

namespace SqlPlanVisualizer.Desktop.ViewModels
{
    /// <summary>Elkülöníti a mentett profilt, a szerkesztett beállításokat és a ténylegesen használatra kijelölt kapcsolatot.</summary>
    public partial class DatabaseConnectionViewModel : ObservableObject
    {
        private readonly IDatabaseConnectionService _databaseConnectionService;
        [ObservableProperty]
        private string _statusMessage = string.Empty;
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(CanManageProfiles), nameof(CanDeleteProfile), nameof(CanUseConnection))]
        private bool _isBusy;
        private readonly DatabaseSession _databaseSession;
        private readonly IDatabaseConnectionProfileService _profileService;
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(CanDeleteProfile), nameof(CanUseConnection))]
        private DatabaseConnectionProfile? _selectedProfile;
        [ObservableProperty]
        private string _profileName = string.Empty;
        private bool _profilesLoaded;
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(CanUseConnection))]
        private bool _isEditingProfile;
        public bool CanUseConnection => !IsBusy && (SelectedProfile is not null || IsEditingProfile ||
            HasActiveConnection && SameConnection(Options, _databaseSession.GetConnectionDetails().Options));
        public bool HasActiveConnection => _databaseSession.HasConfiguration;
        public string ActiveConnectionSummary
        {
            get
            {
                if (!HasActiveConnection) return "Nincs használatra kijelölt kapcsolat.";
                var options = _databaseSession.GetConnectionDetails().Options;
                string? name = Profiles.FirstOrDefault(profile => SameConnection(profile.Options, options))?.Name;
                return (name is null ? "" : name + " · ") + Describe(options);
            }
        }
        public string ActiveConnectionState => HasActiveConnection
            ? "Használatra kijelölve. A lekérdezések ezt a kapcsolatot használják."
            : "Válassz kapcsolatot, majd kattints a Kapcsolat használata gombra.";
        public ObservableCollection<DatabaseConnectionProfile> Profiles { get; } = new();
        public bool CanManageProfiles => _profilesLoaded && !IsBusy;
        public bool CanDeleteProfile => CanManageProfiles && SelectedProfile is not null;

        /// <summary>A profil másolatát teszi a szerkesztőbe; a munkamenet aktív kapcsolata ettől még nem változik.</summary>
        partial void OnSelectedProfileChanged(DatabaseConnectionProfile? value)
        {
            if (value is null) return;
            Options = value.Options.Copy();
            ProfileName = value.Name;
            OnPropertyChanged(nameof(Options));
            IsEditingProfile = false;
            StatusMessage = string.Empty;
        }

        /// <summary>Beolvassa a mentett profilokat, és az aktív munkamenethez igazítja a kijelölést.</summary>
        public async Task LoadProfilesAsync()
        {
            if (IsBusy)
                return;
            IsBusy = true;
            _profilesLoaded = false;
            try
            {
                var profiles = await _profileService.LoadAsync();
                SelectedProfile = null;
                Profiles.Clear();
                foreach (var profile in profiles)
                    Profiles.Add(profile);
                _profilesLoaded = true;
                RestoreActiveSelection();
                StatusMessage = string.Empty;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                DiagnosticLog.Default.Write("DatabaseConnectionViewModel", ex);
                RestoreActiveSelection();
                IsEditingProfile = true;
                StatusMessage = "A mentett kapcsolatok nem tölthetők be. Ellenőrizd a profilfájlt és a hozzáférést, majd próbáld újra. A fájlt nem módosítottuk.";
            }
            finally { IsBusy = false; }
        }

        /// <summary>Új profil szerkesztését kezdi, az aktív kapcsolat lecserélése nélkül.</summary>
        public void NewProfile()
        {
            if (!CanManageProfiles)
                return;
            SelectedProfile = null;
            IsEditingProfile = true;
            ProfileName = string.Empty;
            Options = new();
            OnPropertyChanged(nameof(Options));
            StatusMessage = string.Empty;
        }

        /// <summary>A beállításokat profilként menti és frissíti a listát; jelszó nem része a profilnak.</summary>
        public async Task SaveProfileAsync()
        {
            if (!CanManageProfiles)
                return;
            IsBusy = true;
            try
            {
                var profile = new DatabaseConnectionProfile
                {
                    Id = SelectedProfile?.Id ?? Guid.NewGuid(),
                    Name = ProfileName.Trim(),
                    Options = Options.Copy()
                };
                await _profileService.SaveAsync(profile);
                var previous = Profiles.FirstOrDefault(item => item.Id == profile.Id);
                if (previous is not null)
                    Profiles.Remove(previous);
                Profiles.Add(profile);
                SelectedProfile = profile;
                NotifyActiveConnection();
                StatusMessage = $"A(z) „{profile.Name}” kapcsolat elmentve.";
            }
            catch (ArgumentException ex)
            {
                DiagnosticLog.Default.Write("DatabaseConnectionViewModel", ex);
                StatusMessage = ex.Message;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                DiagnosticLog.Default.Write("DatabaseConnectionViewModel", ex);
                StatusMessage = "Nem sikerült menteni a kapcsolatot. Ellenőrizd a profilfájlt és a hozzáférést. A korábbi mentést nem írtuk felül hibás adatokkal.";
            }
            finally { IsBusy = false; }
        }

        /// <summary>A mentett profilt törli, az esetleg használatban lévő kapcsolatot megőrzi.</summary>
        public async Task DeleteProfileAsync()
        {
            if (!CanDeleteProfile)
                return;
            var profile = SelectedProfile!;
            IsBusy = true;
            try
            {
                await _profileService.DeleteAsync(profile.Id);
                SelectedProfile = null;
                Profiles.Remove(profile);
                RestoreActiveSelection();
                StatusMessage = "A mentett profil törölve.";
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                DiagnosticLog.Default.Write("DatabaseConnectionViewModel", ex);
                StatusMessage = "Nem sikerült törölni a profilt. Ellenőrizd a profilfájlt és a hozzáférést.";
            }
            finally { IsBusy = false; }
        }

        /// <summary>A profilkezelést és a kapcsolattesztet a közös, jelszót csak memóriában tartó munkamenethez köti.</summary>
        public DatabaseConnectionViewModel(IDatabaseConnectionService databaseConnectionService, DatabaseSession databaseSession, IDatabaseConnectionProfileService profileService)
        {
            ArgumentNullException.ThrowIfNull(databaseConnectionService);
            ArgumentNullException.ThrowIfNull(databaseSession);

            _databaseConnectionService = SqlPlanVisualizer.Infrastructure.PostgreSql.DatabaseServiceBoundary.ForConnection(databaseConnectionService);
            _databaseSession = databaseSession;
            ArgumentNullException.ThrowIfNull(profileService);
            _profileService = profileService;

            if (_databaseSession.HasConfiguration)
            {
                Options = _databaseSession.GetConnectionDetails().Options;
                IsEditingProfile = true;
            }
        }

        /// <summary>Az aktív munkamenet adatait állítja vissza akkor is, ha profilja időközben változott.</summary>
        private void RestoreActiveSelection()
        {
            if (HasActiveConnection)
            {
                var active = _databaseSession.GetConnectionDetails().Options;
                SelectedProfile = Profiles.FirstOrDefault(profile => SameConnection(profile.Options, active));
                // Az aktuális munkamenet az irányadó akkor is, ha a mentett profilt módosították vagy törölték.
                Options = active;
                ProfileName = SelectedProfile?.Name ?? string.Empty;
                IsEditingProfile = SelectedProfile is null;
            }
            else
            {
                SelectedProfile = null;
                ProfileName = string.Empty;
                Options = new();
                IsEditingProfile = Profiles.Count == 0;
            }
            OnPropertyChanged(nameof(Options));
            NotifyActiveConnection();
        }

        /// <summary>A kijelölt kapcsolat összegzését és használhatóságát frissíti a kötéseken.</summary>
        private void NotifyActiveConnection()
        {
            OnPropertyChanged(nameof(HasActiveConnection));
            OnPropertyChanged(nameof(ActiveConnectionSummary));
            OnPropertyChanged(nameof(ActiveConnectionState));
            OnPropertyChanged(nameof(CanUseConnection));
        }

        private static bool SameConnection(DatabaseConnectionOptions first, DatabaseConnectionOptions second) =>
            string.Equals(first.Host, second.Host, StringComparison.OrdinalIgnoreCase) && first.Port == second.Port &&
            first.Database == second.Database && first.Username == second.Username && first.Schema == second.Schema && first.TlsMode == second.TlsMode;

        private static string Describe(DatabaseConnectionOptions options) =>
            $"{options.Host}:{options.Port} / {options.Database} · séma: {options.Schema} · felhasználó: {options.Username}";

        public DatabaseConnectionOptions Options { get; private set; } = new();

        public Task<bool> TestConnectionAsync(string password, CancellationToken cancellationToken = default)
        {
            return CheckConnectionAsync(password, false, cancellationToken);
        }

        public Task<bool> UseConnectionAsync(string password, CancellationToken cancellationToken = default)
        {
            return CheckConnectionAsync(password, true, cancellationToken);
        }

        /// <summary>A beállítások pillanatképét teszteli; csak siker és kifejezett használatkérés esetén jelöli ki aktívnak.</summary>
        private async Task<bool> CheckConnectionAsync(string password, bool useConnection,
            CancellationToken cancellationToken)
        {
            if (IsBusy)
                return false;

            IsBusy = true;
            // Pontosan azokat az adatokat tároljuk majd, amelyeket ellenőriztünk.
            var options = Options.Copy();
            StatusMessage = "Kapcsolat ellenőrzése…";

            try
            {

                var info = await _databaseConnectionService.TestConnectionAsync(options, password, cancellationToken);

                // Bezárt ablak esetén ne fogadjuk el utólag a kapcsolatot.
                cancellationToken.ThrowIfCancellationRequested();

                if (useConnection)
                {
                    _databaseSession.Set(options, password);
                    NotifyActiveConnection();
                }

                StatusMessage = $"Sikeres kapcsolódás: {info.DatabaseName}." +
                    (useConnection ? " A kapcsolat használatra kijelölve." : "");

                return true;
            }
            catch (OperationCanceledException)
                when (cancellationToken.IsCancellationRequested)
            {
                StatusMessage = "A kapcsolatteszt megszakítva.";
            }
            catch (SqlPlanVisualizer.Core.Models.Database.DatabaseOperationException ex)
            {
                DiagnosticLog.Default.Write("ConnectionTest", ex);
                StatusMessage = ex.Message;
            }
            catch (ArgumentException ex)
            {
                DiagnosticLog.Default.Write("DatabaseConnectionViewModel", ex);
                StatusMessage = $"Hibás kapcsolati beállítás: {ex.Message}";
            }
            catch (Exception ex)
            {
                DiagnosticLog.Default.Write("DatabaseConnectionViewModel", ex);
                StatusMessage =
                    "Nem sikerült kapcsolódni. Ellenőrizd a szerver elérhetőségét, " +
                    "a bejelentkezési adatokat és a TLS-beállítást.";
            }
            finally
            {
                IsBusy = false;
            }

            return false;
        }
    }
}
