using System.Collections.ObjectModel;
using System.ComponentModel;
using WtExplorer.Hosting;

namespace WtExplorer.WindowFrame;

internal sealed class FolderTab(string path) : INotifyPropertyChanged
{
    private string _title = System.IO.Path.GetFileName(path.TrimEnd('\\')) is { Length: > 0 } name ? name : path;

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Path { get; set; } = path;

    public ExplorerHost? Host { get; set; }

    public string Title
    {
        get => _title;
        set
        {
            _title = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Title)));
        }
    }
}

internal sealed class TabGroup(string name, string colorKey, params string[] paths)
{
    public string Name { get; } = name;

    public string ColorKey { get; } = colorKey;

    public ObservableCollection<FolderTab> Tabs { get; } = new(paths.Select(p => new FolderTab(p)));

    public FolderTab? Active { get; set; }
}
