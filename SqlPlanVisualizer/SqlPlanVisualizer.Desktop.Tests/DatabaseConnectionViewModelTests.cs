using System.IO;
using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Desktop.Services;
using SqlPlanVisualizer.Desktop.ViewModels;
using SqlPlanVisualizer.Infrastructure.FileSystem;
using Xunit;

namespace SqlPlanVisualizer.Desktop.Tests
{
    public sealed class DatabaseConnectionViewModelTests : IDisposable
    {
        private readonly string _directory = Path.Combine(Path.GetTempPath(), "SqlPlanVisualizerTests", Guid.NewGuid().ToString("N"));
        private string ProfilePath => Path.Combine(_directory, "database-connections.json");

        [Fact]
        public async Task SavedProfile_ReloadsWithoutSessionPasswordAndUsesFreshPassword()
        {
            var service = new DatabaseConnectionProfileService(ProfilePath);
            var connection = new FakeConnectionService();
            var session = new DatabaseSession();
            var vm = new DatabaseConnectionViewModel(connection, session, service);
            await vm.LoadProfilesAsync();
            vm.ProfileName = "Szakdolgozat";
            vm.Options.Database = "szakdoga_teszt";
            vm.Options.Username = "tester";
            Assert.True(await vm.UseConnectionAsync("old-session-secret"));
            await vm.SaveProfileAsync();
            Assert.DoesNotContain("old-session-secret", await File.ReadAllTextAsync(ProfilePath));

            var reopened = new DatabaseConnectionViewModel(connection, new DatabaseSession(), new DatabaseConnectionProfileService(ProfilePath));
            await reopened.LoadProfilesAsync();
            reopened.SelectedProfile = Assert.Single(reopened.Profiles);
            Assert.Equal("szakdoga_teszt", reopened.Options.Database);
            reopened.Options.Database = "edited";
            Assert.Equal("szakdoga_teszt", reopened.SelectedProfile.Options.Database);
            Assert.Equal("szakdoga_teszt", session.GetConnectionDetails().Options.Database);
            Assert.True(await reopened.UseConnectionAsync("new-password"));
            Assert.Equal("new-password", connection.LastPassword);
        }

        [Fact]
        public async Task FailedLoad_DisablesSavingAndPreservesFile()
        {
            Directory.CreateDirectory(_directory);
            await File.WriteAllTextAsync(ProfilePath, "broken");
            var vm = new DatabaseConnectionViewModel(new FakeConnectionService(), new DatabaseSession(), new DatabaseConnectionProfileService(ProfilePath));
            await vm.LoadProfilesAsync();
            Assert.False(vm.CanManageProfiles);
            await vm.SaveProfileAsync();
            Assert.Equal("broken", await File.ReadAllTextAsync(ProfilePath));
            Assert.False(vm.IsBusy);
        }

        [Fact]
        public async Task DeleteProfile_DoesNotForgetActiveSession()
        {
            var session = new DatabaseSession();
            var vm = new DatabaseConnectionViewModel(new FakeConnectionService(), session, new DatabaseConnectionProfileService(ProfilePath));
            await vm.LoadProfilesAsync();
            vm.ProfileName = "Helyi";
            vm.Options.Database = "test";
            vm.Options.Username = "tester";
            await vm.UseConnectionAsync("secret");
            await vm.SaveProfileAsync();
            await vm.DeleteProfileAsync();
            Assert.Empty(vm.Profiles);
            Assert.Null(vm.SelectedProfile);
            Assert.True(session.HasConfiguration);
            Assert.Equal("test", session.GetConnectionDetails().Options.Database);
        }

        [Fact]
        public async Task Reopening_SelectsMatchingActiveProfileWithoutTestingOrExposingPassword()
        {
            var profiles = new DatabaseConnectionProfileService(ProfilePath);
            var options = new DatabaseConnectionOptions { Host = "db.example", Port = 5433, Database = "lab", Schema = "szakdoga_lab", Username = "adam" };
            var profile = new DatabaseConnectionProfile { Id = Guid.NewGuid(), Name = "Szakdolgozat", Options = options.Copy() };
            await profiles.SaveAsync(profile);
            var session = new DatabaseSession();
            session.Set(options, "memory-only-secret");
            var service = new FakeConnectionService();
            var vm = new DatabaseConnectionViewModel(service, session, profiles);
            await vm.LoadProfilesAsync();
            Assert.Equal(profile.Id, vm.SelectedProfile!.Id);
            Assert.False(vm.IsEditingProfile);
            Assert.True(vm.CanUseConnection);
            Assert.True(vm.HasActiveConnection);
            Assert.Contains("Szakdolgozat", vm.ActiveConnectionSummary);
            Assert.Contains("db.example:5433 / lab", vm.ActiveConnectionSummary);
            Assert.Contains("szakdoga_lab", vm.ActiveConnectionSummary);
            Assert.Contains("adam", vm.ActiveConnectionSummary);
            Assert.Empty(vm.StatusMessage);
            Assert.DoesNotContain("memory-only-secret", vm.ActiveConnectionSummary + vm.ActiveConnectionState + vm.StatusMessage + vm.LastTestSummary);
            Assert.Contains("még nem történt", vm.LastTestSummary);
            Assert.Equal(0, service.Calls);
            vm.Options.Database = "edited";
            Assert.Equal("lab", vm.SelectedProfile.Options.Database);
            Assert.Equal("lab", session.GetConnectionDetails().Options.Database);
            Assert.Contains("/ lab", vm.ActiveConnectionSummary);
        }

        [Fact]
        public async Task ActiveConnectionWithoutMatchingProfile_RemainsEditableAndClearlyShown()
        {
            var profiles = new DatabaseConnectionProfileService(ProfilePath);
            await profiles.SaveAsync(new() { Id = Guid.NewGuid(), Name = "Másik", Options = new() { Database = "other", Username = "tester" } });
            var session = new DatabaseSession();
            session.Set(new() { Database = "active", Username = "tester" }, "secret");
            var vm = new DatabaseConnectionViewModel(new FakeConnectionService(), session, profiles);
            await vm.LoadProfilesAsync();
            Assert.Null(vm.SelectedProfile);
            Assert.True(vm.IsEditingProfile);
            Assert.True(vm.CanUseConnection);
            Assert.Equal("active", vm.Options.Database);
            Assert.Contains("/ active", vm.ActiveConnectionSummary);
            Assert.DoesNotContain("Másik", vm.ActiveConnectionSummary);
            vm.IsEditingProfile = false;
            Assert.True(vm.CanUseConnection);
        }

        [Fact]
        public async Task MatchingProfile_RequiresSameSchemaAndTlsMode()
        {
            var profiles = new DatabaseConnectionProfileService(ProfilePath);
            var options = new DatabaseConnectionOptions { Database = "active", Username = "tester" };
            await profiles.SaveAsync(new() { Id = Guid.NewGuid(), Name = "Másik séma", Options = new() { Database = "active", Username = "tester", Schema = "other" } });
            await profiles.SaveAsync(new() { Id = Guid.NewGuid(), Name = "Másik TLS", Options = new() { Database = "active", Username = "tester", TlsMode = SqlPlanVisualizer.Core.Enums.DatabaseTlsMode.Disable } });
            var session = new DatabaseSession();
            session.Set(options, "secret");
            var vm = new DatabaseConnectionViewModel(new FakeConnectionService(), session, profiles);
            await vm.LoadProfilesAsync();
            Assert.Null(vm.SelectedProfile);
            Assert.Equal("public", vm.Options.Schema);
            Assert.Equal(SqlPlanVisualizer.Core.Enums.DatabaseTlsMode.VerifyFull, vm.Options.TlsMode);
        }

        [Fact]
        public async Task TestingAnotherProfile_DoesNotChangeActiveConnection()
        {
            var profiles = new DatabaseConnectionProfileService(ProfilePath);
            var other = new DatabaseConnectionProfile { Id = Guid.NewGuid(), Name = "Másik", Options = new() { Database = "other", Username = "tester" } };
            await profiles.SaveAsync(other);
            var session = new DatabaseSession();
            session.Set(new() { Database = "active", Username = "tester" }, "active-secret");
            var vm = new DatabaseConnectionViewModel(new FakeConnectionService(), session, profiles);
            await vm.LoadProfilesAsync();
            vm.SelectedProfile = Assert.Single(vm.Profiles);
            Assert.Empty(vm.StatusMessage);
            Assert.True(await vm.TestConnectionAsync("other-secret"));
            Assert.Equal("Sikeres kapcsolódás: other.", vm.StatusMessage);
            Assert.Contains("/ active", vm.ActiveConnectionSummary);
            Assert.Contains("/ other", vm.LastTestSummary);
            Assert.Contains("teszt idején", vm.LastTestSummary);
            Assert.Equal("active", session.GetConnectionDetails().Options.Database);
            Assert.True(await vm.UseConnectionAsync("other-secret"));
            Assert.Contains("Másik", vm.ActiveConnectionSummary);
            Assert.Contains("/ other", vm.ActiveConnectionSummary);
            Assert.Equal("other", session.GetConnectionDetails().Options.Database);
        }

        [Fact]
        public async Task FailedRetest_DoesNotMisreportTheConfiguredConnectionAsReachable()
        {
            var session = new DatabaseSession();
            session.Set(new() { Database = "active", Username = "tester" }, "secret");
            var service = new FakeConnectionService { Failure = new InvalidOperationException("unavailable") };
            var vm = new DatabaseConnectionViewModel(service, session, new DatabaseConnectionProfileService(ProfilePath));
            await vm.LoadProfilesAsync();
            Assert.False(await vm.TestConnectionAsync("secret"));
            Assert.False(string.IsNullOrWhiteSpace(vm.StatusMessage));
            Assert.True(vm.HasActiveConnection);
            Assert.Contains("/ active", vm.ActiveConnectionSummary);
            Assert.Contains("Sikertelen", vm.LastTestSummary);
            Assert.DoesNotContain("elérhető volt", vm.LastTestSummary);
            Assert.Equal("active", session.GetConnectionDetails().Options.Database);
        }

        [Fact]
        public async Task ProfileLoadFailure_KeepsActiveIdentityAndOptions()
        {
            Directory.CreateDirectory(_directory);
            await File.WriteAllTextAsync(ProfilePath, "broken");
            var session = new DatabaseSession();
            session.Set(new() { Database = "active", Username = "tester" }, "secret");
            var vm = new DatabaseConnectionViewModel(new FakeConnectionService(), session, new DatabaseConnectionProfileService(ProfilePath));
            await vm.LoadProfilesAsync();
            Assert.False(vm.CanManageProfiles);
            Assert.True(vm.HasActiveConnection);
            Assert.True(vm.CanUseConnection);
            Assert.Equal("active", vm.Options.Database);
            Assert.Contains("/ active", vm.ActiveConnectionSummary);
        }

        [Fact]
        public async Task NoActiveSession_DoesNotAutomaticallyChooseSavedProfile()
        {
            var profiles = new DatabaseConnectionProfileService(ProfilePath);
            await profiles.SaveAsync(new() { Id = Guid.NewGuid(), Name = "Helyi", Options = new() { Database = "saved", Username = "tester" } });
            var vm = new DatabaseConnectionViewModel(new FakeConnectionService(), new DatabaseSession(), profiles);
            await vm.LoadProfilesAsync();
            Assert.Null(vm.SelectedProfile);
            Assert.False(vm.HasActiveConnection);
            Assert.False(vm.CanUseConnection);
            Assert.Contains("Nincs", vm.ActiveConnectionSummary);
            Assert.Empty(vm.StatusMessage);
        }

        private sealed class FakeConnectionService : IDatabaseConnectionService
        {
            public int Calls { get; private set; }
            public Exception? Failure { get; set; }
            public string? LastPassword
            {
                get; private set;
            }
            public Task<DatabaseConnectionInfo> TestConnectionAsync(DatabaseConnectionOptions options, string password, CancellationToken cancellationToken = default)
            {
                Calls++;
                LastPassword = password;
                if (Failure is not null) throw Failure;
                return Task.FromResult(new DatabaseConnectionInfo { DatabaseName = options.Database, Username = options.Username, ServerVersion = "test" });
            }
        }

        public void Dispose()
        {
            if (Directory.Exists(_directory))
                Directory.Delete(_directory, recursive: true);
        }
    }
}
