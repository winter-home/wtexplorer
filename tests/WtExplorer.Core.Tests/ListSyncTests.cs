using System.Collections.ObjectModel;
using WtExplorer.Core;

namespace WtExplorer.Core.Tests;

public class ListSyncTests
{
    // 값이 같은 다른 객체를 만들 수 있게 레코드로 둔다. 목록은 모델을 값이 아니라 객체로 구분해야 한다.
    private sealed record Model(string Name);

    private sealed class Entry(Model model)
    {
        public Model Model { get; } = model;
    }

    [Fact]
    public void 목록은_모델의_순서와_같아지고_남는_항목은_같은_객체로_남는다()
    {
        var random = new Random(7);
        var entries = new ObservableCollection<Entry>();
        var models = new List<Model>();
        var created = 0;

        for (var round = 0; round < 300; round++)
        {
            for (var change = random.Next(4); change > 0; change--)
            {
                switch (random.Next(5))
                {
                    case 0:
                        models.Insert(random.Next(models.Count + 1), new Model($"m{created++}"));
                        break;
                    case 1 when models.Count > 0:
                        models.RemoveAt(random.Next(models.Count));
                        break;
                    case 2 when models.Count > 1:
                        var from = random.Next(models.Count);
                        var moved = models[from];
                        models.RemoveAt(from);
                        models.Insert(random.Next(models.Count + 1), moved);
                        break;
                    case 3 when models.Count > 0:
                        var replaced = random.Next(models.Count);
                        models[replaced] = models[replaced] with { };
                        break;
                    case 4 when random.Next(10) == 0:
                        models.Clear();
                        break;
                }
            }

            var before = entries.ToDictionary<Entry, Model>(entry => entry.Model, ReferenceEqualityComparer.Instance);
            ListSync.Apply(entries, models, entry => entry.Model, model => new Entry(model));

            Assert.Equal<Model>(models, entries.Select(entry => entry.Model), ReferenceEqualityComparer.Instance);
            Assert.All(entries, entry => Assert.True(!before.TryGetValue(entry.Model, out var kept) || ReferenceEquals(kept, entry)));
        }
    }
}
