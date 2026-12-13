using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace StartMenuCategoryEditor.Models;

public sealed class StartMenuAppItem : INotifyPropertyChanged
{
    private int _categoryId;
    private int _originalCategoryId;
    private bool _hasRegistryEntry;

    public string RegistryRelativePath { get; init; } = "";
    public string Prefix { get; init; } = "W~";
    public string AppId { get; init; } = "";
    public string DisplayName { get; init; } = "";
    public bool IsInstalled { get; init; }

    public string AppTypeLabel => Prefix == "P~" ? "Store / UWP" : "Desktop";

    public string FullRegistryPath =>
        $@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Start\TileProperties\{RegistryRelativePath}";

    public bool HasRegistryEntry
    {
        get => _hasRegistryEntry;
        set
        {
            if (_hasRegistryEntry != value)
            {
                _hasRegistryEntry = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsModified));
            }
        }
    }

    public int OriginalCategoryId
    {
        get => _originalCategoryId;
        set
        {
            if (_originalCategoryId != value)
            {
                _originalCategoryId = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsModified));
            }
        }
    }

    public int CategoryId
    {
        get => _categoryId;
        set
        {
            if (_categoryId != value)
            {
                _categoryId = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(Category));
                OnPropertyChanged(nameof(CategoryName));
                OnPropertyChanged(nameof(IsModified));
            }
        }
    }

    public CategoryDefinition Category
    {
        get => StartMenuCategories.Resolve(_categoryId);
        set
        {
            if (value != null && !value.IsAllFilter)
            {
                CategoryId = value.PrimaryId;
            }
        }
    }

    public string CategoryName => Category.Name;

    public bool IsModified => _categoryId != _originalCategoryId;

    public void CommitChanges()
    {
        OriginalCategoryId = CategoryId;
        HasRegistryEntry = true;
    }

    public void RevertChanges()
    {
        CategoryId = OriginalCategoryId;
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
