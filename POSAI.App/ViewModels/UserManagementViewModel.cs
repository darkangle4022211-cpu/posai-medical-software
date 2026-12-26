using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using POSAI.App.Infrastructure;
using POSAI.Core.Domain;
using POSAI.Data.Services;
using POSAI.Services.Security;
using Microsoft.Extensions.DependencyInjection;

namespace POSAI.App.ViewModels
{
    public partial class UserManagementViewModel : ViewModelBase
    {
        private readonly IPharmacyDataService _dataService;
        private readonly ISecurityService _security;
        private readonly MainWindowViewModel _mainVm;

        [ObservableProperty] private string _newUsername = string.Empty;
        [ObservableProperty] private string _newPassword = string.Empty;
        [ObservableProperty] private string _newRole = string.Empty;
        
        [ObservableProperty] private string _statusMessage = string.Empty;
        [ObservableProperty] private User? _selectedUser;

        public ObservableCollection<User> Users { get; } = new();
        public ObservableCollection<string> Roles { get; } = new();

        public UserManagementViewModel(IPharmacyDataService dataService, ISecurityService security, MainWindowViewModel mainVm)
        {
            _dataService = dataService;
            _security = security;
            _mainVm = mainVm;
        }

        public async Task InitializeAsync()
        {
            Roles.Clear();
            if (_mainVm.CurrentUser != null)
            {
                if (_mainVm.CurrentUser.UserRole.Equals("SuperAdmin", StringComparison.OrdinalIgnoreCase))
                {
                    Roles.Add("Manager");
                }
                else if (_mainVm.CurrentUser.UserRole.Equals("Manager", StringComparison.OrdinalIgnoreCase))
                {
                    Roles.Add("Employee");
                }
            }
            if (Roles.Count > 0)
            {
                NewRole = Roles[0];
            }

            await RefreshAsync().ConfigureAwait(true);
        }

        [RelayCommand]
        public async Task RefreshAsync()
        {
            IsBusy = true;
            try
            {
                var list = await _dataService.GetAllUsersAsync().ConfigureAwait(true);
                Users.Clear();

                bool isManager = _mainVm.CurrentUser != null && 
                                 _mainVm.CurrentUser.UserRole.Equals("Manager", StringComparison.OrdinalIgnoreCase);

                // Calculate display status for each user
                foreach (var u in list)
                {
                    if (u.IsLocked == 1)
                    {
                        u.DisplayStatus = "Locked";
                    }
                    else if (u.UserRole.Equals("Employee", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(u.CreatedBy))
                    {
                        var creator = list.FirstOrDefault(x => x.Username.Equals(u.CreatedBy, StringComparison.OrdinalIgnoreCase));
                        if (creator != null && creator.IsLocked == 1)
                        {
                            u.DisplayStatus = "Locked (Manager Locked)";
                        }
                        else
                        {
                            u.DisplayStatus = "Active";
                        }
                    }
                    else
                    {
                        u.DisplayStatus = "Active";
                    }
                }

                // Filter and sort list hierarchically in memory
                var filteredSorted = list
                    .Where(u => {
                        if (isManager && _mainVm.CurrentUser != null)
                        {
                            var currentUsername = _mainVm.CurrentUser.Username;
                            return u.Username.Equals(currentUsername, StringComparison.OrdinalIgnoreCase) ||
                                   (u.UserRole.Equals("Employee", StringComparison.OrdinalIgnoreCase) &&
                                    !string.IsNullOrEmpty(u.CreatedBy) &&
                                    u.CreatedBy.Equals(currentUsername, StringComparison.OrdinalIgnoreCase));
                        }
                        return true;
                    })
                    .OrderBy(u => GetHierarchyPath(u, list))
                    .ToList();

                foreach (var u in filteredSorted)
                {
                    Users.Add(u);
                }

                StatusMessage = $"Loaded {Users.Count} user accounts.";
            }
            catch (Exception ex)
            {
                StatusMessage = "Failed to load users: " + ex.Message;
            }
            finally
            {
                IsBusy = false;
            }
        }

        [RelayCommand]
        public async Task CreateUserAsync()
        {
            StatusMessage = string.Empty;

            if (string.IsNullOrWhiteSpace(NewUsername))
            {
                StatusMessage = "Username is required.";
                return;
            }

            if (string.IsNullOrWhiteSpace(NewPassword))
            {
                StatusMessage = "Password is required.";
                return;
            }

            if (NewPassword.Length < 4)
            {
                StatusMessage = "Password must be at least 4 characters.";
                return;
            }

            if (string.IsNullOrWhiteSpace(NewRole))
            {
                StatusMessage = "User role is required.";
                return;
            }

            IsBusy = true;
            try
            {
                var existing = await _dataService.GetUserAsync(NewUsername.Trim()).ConfigureAwait(true);
                if (existing != null)
                {
                    StatusMessage = $"Username '{NewUsername.Trim()}' already exists.";
                    return;
                }

                var hashed = _security.HashPassword(NewPassword.Trim());

                // Get the current store's license key to tie this user to the store, ONLY if they are an Employee
                string? licenseKey = null;
                if (NewRole.Equals("Employee", StringComparison.OrdinalIgnoreCase))
                {
                    try
                    {
                        var app = (POSAI.App.App)System.Windows.Application.Current;
                        var settings = app.Services.GetRequiredService<POSAI.Services.Settings.ISettingsService>();
                        licenseKey = await settings.GetLicenseKeyAsync().ConfigureAwait(true);
                    }
                    catch { }
                }

                var user = new User
                {
                    Username = NewUsername.Trim(),
                    PasswordHash = hashed,
                    UserRole = NewRole,
                    CreatedBy = _mainVm.CurrentUser?.Username,
                    LicenseKey = licenseKey
                };

                await _dataService.CreateUserAsync(user).ConfigureAwait(true);
                
                NewUsername = string.Empty;
                NewPassword = string.Empty;
                if (Roles.Count > 0)
                {
                    NewRole = Roles[0];
                }
                
                StatusMessage = "User account created successfully.";
                await RefreshAsync().ConfigureAwait(true);
            }
            catch (Exception ex)
            {
                StatusMessage = "Failed to create user: " + ex.Message;
            }
            finally
            {
                IsBusy = false;
            }
        }

        [RelayCommand]
        public async Task DeleteUserAsync()
        {
            StatusMessage = string.Empty;
            if (SelectedUser == null)
            {
                StatusMessage = "Please select a user to delete.";
                return;
            }

            // Safety check: Don't delete the default 'superadmin'
            if (SelectedUser.Username.Equals("superadmin", StringComparison.OrdinalIgnoreCase))
            {
                StatusMessage = "The default 'superadmin' account cannot be deleted for safety.";
                return;
            }

            // Safety check: Don't delete any SuperAdmin or Manager account if a Manager is logged in
            bool isManager = _mainVm.CurrentUser != null && 
                             _mainVm.CurrentUser.UserRole.Equals("Manager", StringComparison.OrdinalIgnoreCase);
            if (isManager && (!SelectedUser.UserRole.Equals("Employee", StringComparison.OrdinalIgnoreCase) || 
                              !string.Equals(SelectedUser.CreatedBy, _mainVm.CurrentUser.Username, StringComparison.OrdinalIgnoreCase)))
            {
                StatusMessage = "You do not have permission to delete this account.";
                return;
            }

            IsBusy = true;
            try
            {
                await _dataService.DeleteUserAsync(SelectedUser.Username).ConfigureAwait(true);
                StatusMessage = $"User '{SelectedUser.Username}' deleted successfully.";
                SelectedUser = null;
                await RefreshAsync().ConfigureAwait(true);
            }
            catch (Exception ex)
            {
                StatusMessage = "Failed to delete user: " + ex.Message;
            }
            finally
            {
                IsBusy = false;
            }
        }

        public bool IsSuperAdmin => _mainVm.CurrentUser != null && 
                                    _mainVm.CurrentUser.UserRole.Equals("SuperAdmin", StringComparison.OrdinalIgnoreCase);

        [RelayCommand]
        public async Task ToggleLockoutAsync(User? user)
        {
            StatusMessage = string.Empty;
            var target = user ?? SelectedUser;
            if (target == null)
            {
                StatusMessage = "Please select a user to lock/unlock.";
                return;
            }

            bool isManager = _mainVm.CurrentUser != null && 
                             _mainVm.CurrentUser.UserRole.Equals("Manager", StringComparison.OrdinalIgnoreCase);
            if (target.Username.Equals("superadmin", StringComparison.OrdinalIgnoreCase) || 
                target.UserRole.Equals("SuperAdmin", StringComparison.OrdinalIgnoreCase) ||
                (isManager && (!target.UserRole.Equals("Employee", StringComparison.OrdinalIgnoreCase) ||
                               !string.Equals(target.CreatedBy, _mainVm.CurrentUser.Username, StringComparison.OrdinalIgnoreCase))))
            {
                StatusMessage = "You do not have permission to modify this account status.";
                return;
            }

            IsBusy = true;
            try
            {
                bool newLockState = target.IsLocked == 0;
                await _dataService.UpdateUserLockoutStatusAsync(target.Username, newLockState).ConfigureAwait(true);
                
                string stateText = newLockState ? "locked" : "unlocked";
                StatusMessage = $"User '{target.Username}' has been {stateText} successfully.";
                
                await RefreshAsync().ConfigureAwait(true);
            }
            catch (Exception ex)
            {
                StatusMessage = "Failed to update lockout status: " + ex.Message;
            }
            finally
            {
                IsBusy = false;
            }
        }

        private string GetHierarchyPath(User u, System.Collections.Generic.IEnumerable<User> allUsers)
        {
            if (u.Username.Equals("superadmin", StringComparison.OrdinalIgnoreCase))
            {
                return "0_superadmin";
            }
            if (u.UserRole.Equals("Manager", StringComparison.OrdinalIgnoreCase))
            {
                return $"1_superadmin/{u.Username.ToLowerInvariant()}";
            }
            // Employee
            var creator = u.CreatedBy?.ToLowerInvariant() ?? "unknown";
            return $"1_superadmin/{creator}/2_{u.Username.ToLowerInvariant()}";
        }
    }
}
