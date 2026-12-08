using Refan.App.Mvvm;
using Refan.Core.Config;

namespace Refan.App.ViewModels;

public sealed class ProfileViewModel(Profile profile, MainViewModel main) : ObservableObject
{
    private bool _isActive;

    public Profile Model => profile;
    public string Id => profile.Id;

    public string Name
    {
        get => profile.Name;
        set
        {
            if (string.IsNullOrWhiteSpace(value)) return;
            profile.Name = value.Trim();
            OnPropertyChanged();
            main.MarkDirty();
        }
    }

    public bool IsActive { get => _isActive; set => Set(ref _isActive, value); }
}
