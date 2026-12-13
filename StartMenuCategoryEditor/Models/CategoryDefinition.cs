using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;

namespace StartMenuCategoryEditor.Models;

public sealed class CategoryDefinition : INotifyPropertyChanged
{
    private int _itemCount;
    private bool _isDragOver;

    public string Key { get; init; } = "";
    public string Name { get; init; } = "";
    public int PrimaryId { get; init; }
    public int[] MemberIds { get; init; } = Array.Empty<int>();
    public string AccentHex { get; init; } = "#71717A";
    public string Description { get; init; } = "";
    public bool IsAllFilter { get; init; }

    public SolidColorBrush AccentBrush => new((Color)ColorConverter.ConvertFromString(AccentHex));

    public string IdLabel => IsAllFilter
        ? "All"
        : MemberIds.Length > 1
            ? $"ID {PrimaryId} (+{string.Join(",", MemberIds.Where(i => i != PrimaryId))})"
            : $"ID {PrimaryId}";

    public int ItemCount
    {
        get => _itemCount;
        set
        {
            if (_itemCount != value)
            {
                _itemCount = value;
                OnPropertyChanged();
            }
        }
    }

    public bool IsDragOver
    {
        get => _isDragOver;
        set
        {
            if (_isDragOver != value)
            {
                _isDragOver = value;
                OnPropertyChanged();
            }
        }
    }

    public bool MatchesId(int id) => IsAllFilter || MemberIds.Contains(id);

    public override string ToString() => IsAllFilter ? Name : $"{Name} (ID {PrimaryId})";

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public static class StartMenuCategories
{
    public static readonly CategoryDefinition All = new()
    {
        Key = "all",
        Name = "All Apps",
        PrimaryId = -1,
        AccentHex = "#A1A1AA",
        Description = "Show all Start Menu apps across every category",
        IsAllFilter = true
    };

    public static readonly IReadOnlyList<CategoryDefinition> BuiltIn = new List<CategoryDefinition>
    {
        new()
        {
            Key = "productivity",
            Name = "Productivity",
            PrimaryId = 13,
            MemberIds = new[] { 13, 5, 20 },
            AccentHex = "#3B82F6",
            Description = "Office, email, notes, security, and business apps"
        },
        new()
        {
            Key = "utilities",
            Name = "Utilities & Tools",
            PrimaryId = 9,
            MemberIds = new[] { 9 },
            AccentHex = "#06B6D4",
            Description = "System utilities, hardware tools, and helpers"
        },
        new()
        {
            Key = "developer",
            Name = "Developer Tools",
            PrimaryId = 15,
            MemberIds = new[] { 15 },
            AccentHex = "#8B5CF6",
            Description = "Terminals, IDEs, compilers, and dev tools"
        },
        new()
        {
            Key = "creativity",
            Name = "Creativity",
            PrimaryId = 23,
            MemberIds = new[] { 23, 7, 6, 22 },
            AccentHex = "#EC4899",
            Description = "Photo, video, 3D, and design applications"
        },
        new()
        {
            Key = "games",
            Name = "Games",
            PrimaryId = 3,
            MemberIds = new[] { 3 },
            AccentHex = "#22C55E",
            Description = "Games and gaming launchers"
        },
        new()
        {
            Key = "entertainment",
            Name = "Entertainment",
            PrimaryId = 16,
            MemberIds = new[] { 16, 26 },
            AccentHex = "#F97316",
            Description = "Streaming, video, and media apps"
        },
        new()
        {
            Key = "music",
            Name = "Music & Audio",
            PrimaryId = 17,
            MemberIds = new[] { 17 },
            AccentHex = "#EAB308",
            Description = "Music players, audio editors, and sound tools"
        },
        new()
        {
            Key = "social",
            Name = "Social",
            PrimaryId = 8,
            MemberIds = new[] { 8, 2 },
            AccentHex = "#14B8A6",
            Description = "Messaging, browsers, and communication apps"
        },
        new()
        {
            Key = "reading",
            Name = "Information & Reading",
            PrimaryId = 14,
            MemberIds = new[] { 14, 21, 24, 25 },
            AccentHex = "#6366F1",
            Description = "News, weather, maps, and e-book readers"
        },
        new()
        {
            Key = "accessibility",
            Name = "Accessibility",
            PrimaryId = 1,
            MemberIds = new[] { 1 },
            AccentHex = "#10B981",
            Description = "Magnifier, Narrator, Live Captions, Voice Access"
        },
        new()
        {
            Key = "other",
            Name = "Other / Uncategorized",
            PrimaryId = 0,
            MemberIds = new[] { 0, 4, 10, 11, 12, 18, 19 },
            AccentHex = "#71717A",
            Description = "Uncategorized or Other bucket"
        }
    };

    public static CategoryDefinition Resolve(int categoryId)
    {
        foreach (var cat in BuiltIn)
        {
            if (cat.MemberIds.Contains(categoryId))
                return cat;
        }
        return BuiltIn[^1]; // Fallback to Other / Uncategorized
    }
}
