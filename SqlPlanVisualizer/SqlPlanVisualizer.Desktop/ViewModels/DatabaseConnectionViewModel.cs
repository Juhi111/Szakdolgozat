using SqlPlanVisualizer.Infrastructure.Diagnostics;
using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Desktop.Services;
using System.Collections.ObjectModel;
using System.IO;
using System.Text.Json;

namespace SqlPlanVisualizer.Desktop.ViewModels
{
    public class DatabaseConnectionViewModel : ViewModelBase
    {
        private readonly IDatabaseConnectionService _databaseConnectionService;
        private string _statusMessage = "Nincs kijelölt kapcsolat.";
        private string _lastTestSummary = "Ebben az ablakban még nem történt kapcsolatteszt.";
        private bool _isBusy;
        private readonly DatabaseSession _databaseSession;
        private readonly IDatabaseConnectionProfileService _profileService;
        private DatabaseConnectionProfile? _selectedProfile;
        private string _profileName = string.Empty;
        private bool _profilesLoaded;
        private bool _isEditingProfile;
        public bool CanUseConnection => !IsBusy && (SelectedProfile is not null || IsEditingProfile ||
            HasActiveConnection && SameConnection(Options, _databaseSession.GetConnectionDetails().Options));
        public bool IsEditingProfile
        {
            get => _isEditingProfile;
            set
            {
                if (_isEditingProfile == value) return;
                _isEditingProfile = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(CanUseConnection));
            }
        }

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
        public string LastTestSummary
        {
            get => _lastTestSummary;
            private set { _lastTestSummary = value; OnPropertyChanged(); }
        }

        public ObservableCollection<DatabaseConnectionProfile> Profiles { get; } = new();
        public bool CanManageProfiles => _profilesLoaded && !IsBusy;
        public bool CanDeleteProfile => CanManageProfiles && SelectedProfile is not null;

        public string ProfileName
        {
            get => _profileName;
            set
            {
                _profileName = value;
                OnPropertyChanged();
            }
        }

        public DatabaseConnectionProfile? SelectedProfile
        {
            get => _selectedProfile;
            set
            {
                if (_selectedProfile == value)
                    return;
                _selectedProfile = value;
                if (value is not null)
                {
                    Options = value.Options.Copy();
                    ProfileName = value.Name;
                    OnPropertyChanged(nameof(Options));
                    IsEditingProfile = false;
                    StatusMessage = "Kapcsolat betöltve. Add meg a jelszót, majd válaszd a Kapcsolat használata gombot.";
                }
                OnPropertyChanged();
                OnPropertyChanged(nameof(CanDeleteProfile));
                OnPropertyChanged(nameof(CanUseConnection));
            }
        }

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
                StatusMessage = HasActiveConnection
                    ? "A használatra kijelölt kapcsolat adatai betöltve. Új teszthez vagy másik kapcsolat használatához add meg a jelszót."
                    : "Válassz mentett kapcsolatot, vagy add meg egy új kapcsolat adatait.";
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

        public void NewProfile()
        {
            if (!CanManageProfiles)
                return;
            SelectedProfile = null;
            IsEditingProfile = true;
            ProfileName = string.Empty;
            Options = new();
            OnPropertyChanged(nameof(Options));
            StatusMessage = "Add meg az új kapcsolat nevét és adatait. A mentéshez nem szükséges jelszó.";
        }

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
                StatusMessage = $"A(z) „{profile.Name}” kapcsolat elmentve, jelszó nélkül. A mentés nem végez kapcsolattesztet.";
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
                StatusMessage = "A mentett profil törölve. A használatra kiválasztott kapcsolat változatlan maradt.";
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                DiagnosticLog.Default.Write("DatabaseConnectionViewModel", ex);
                StatusMessage = "Nem sikerült törölni a profilt. Ellenőrizd a profilfájlt és a hozzáférést.";
            }
            finally { IsBusy = false; }
        }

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
                StatusMessage = "A használatra kijelölt kapcsolat beállításai betöltve. Új teszthez add meg a jelszót.";
            }
        }

        private void RestoreActiveSelection()
        {
            if (HasActiveConnection)
            {
                var active = _databaseSession.GetConnectionDetails().Options;
                SelectedProfile = Profiles.FirstOrDefault(profile => SameConnection(profile.Options, active));
                // The live session remains authoritative even if a saved profile was changed or removed.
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

        public string StatusMessage
        {
            get => _statusMessage;
            set
            {
                if (_statusMessage == value)
                    return;

                _statusMessage = value;
                OnPropertyChanged();
            }
        }

        public bool IsBusy
        {
            get => _isBusy;
            set
            {
                if (_isBusy == value)
                    return;

                _isBusy = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(CanManageProfiles));
                OnPropertyChanged(nameof(CanDeleteProfile));
                OnPropertyChanged(nameof(CanUseConnection));
            }
        }

        public Task<bool> TestConnectionAsync(string password, CancellationToken cancellationToken = default)
        {
            return CheckConnectionAsync(password, false, cancellationToken);
        }

        public Task<bool> UseConnectionAsync(string password, CancellationToken cancellationToken = default)
        {
            return CheckConnectionAsync(password, true, cancellationToken);
        }

        private async Task<bool> CheckConnectionAsync(string password, bool useConnection,
            CancellationToken cancellationToken)
        {
            if (IsBusy)
                return false;

            IsBusy = true;
            // Pontosan azokat az adatokat tároljuk majd, amelyeket ellenőriztünk.
            var options = Options.Copy();
            StatusMessage = "Kapcsolat ellenőrzése…";
            LastTestSummary = "Teszt folyamatban: " + Describe(options);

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

                LastTestSummary = $"Legutóbbi sikeres teszt: {DateTimeOffset.Now:HH:mm:ss} · {Describe(options)}. A szerver a teszt idején elérhető volt.";
                StatusMessage = $"Sikeres kapcsolódás! Adatbázis: {info.DatabaseName}, felhasználó: {info.Username}, PostgreSQL-verzió: {info.ServerVersion}. " +
                    (useConnection ? "Ez a kapcsolat lett használatra kijelölve." : "A teszt nem változtatta meg a használatra kijelölt kapcsolatot.");

                return true;
            }
            catch (OperationCanceledException)
                when (cancellationToken.IsCancellationRequested)
            {
                StatusMessage = "A kapcsolatteszt megszakítva.";
                LastTestSummary = "Megszakított teszt: " + Describe(options);
            }
            catch (SqlPlanVisualizer.Core.Models.Database.DatabaseOperationException ex)
            {
                DiagnosticLog.Default.Write("ConnectionTest", ex);
                StatusMessage = ex.Message;
                LastTestSummary = "Sikertelen teszt: " + Describe(options);
            }
            catch (ArgumentException ex)
            {
                DiagnosticLog.Default.Write("DatabaseConnectionViewModel", ex);
                StatusMessage = $"Hibás kapcsolati beállítás: {ex.Message}";
                LastTestSummary = "Sikertelen teszt: " + Describe(options);
            }
            catch (Exception ex)
            {
                DiagnosticLog.Default.Write("DatabaseConnectionViewModel", ex);
                StatusMessage =
                    "Nem sikerült kapcsolódni. Ellenőrizd a szerver elérhetőségét, " +
                    "a bejelentkezési adatokat és a TLS-beállítást.";
                LastTestSummary = "Sikertelen teszt: " + Describe(options);
            }
            finally
            {
                IsBusy = false;
            }

            return false;
        }
    }
}
