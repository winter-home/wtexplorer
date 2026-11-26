using System.Collections.ObjectModel;

namespace WtExplorer.Core;

public static class ListSync
{
    // 목록을 통째로 바꾸지 않고 모델의 순서에 맞게 빼고 넣고 옮긴다. 모델이 그대로 있는 항목은 같은 객체로 남는다. 모델 목록에는 같은 객체가 한 번씩만 있어야 한다.
    public static void Apply<TModel, TEntry>(
        ObservableCollection<TEntry> entries, IReadOnlyList<TModel> models, Func<TEntry, TModel> modelOf, Func<TModel, TEntry> create)
        where TModel : class
    {
        // 모델은 값이 아니라 객체로 구분한다. 아래의 자리 찾기와 기준이 다르면 값이 같은 다른 객체로 바뀐 모델의 옛 항목이 남는다.
        var live = models.ToHashSet<TModel>(ReferenceEqualityComparer.Instance);
        for (var i = entries.Count - 1; i >= 0; i--)
        {
            if (!live.Contains(modelOf(entries[i])))
            {
                entries.RemoveAt(i);
            }
        }

        for (var i = 0; i < models.Count; i++)
        {
            var at = i;
            while (at < entries.Count && modelOf(entries[at]) != models[i])
            {
                at++;
            }

            if (at == entries.Count)
            {
                entries.Insert(i, create(models[i]));
            }
            else if (at != i)
            {
                entries.Move(at, i);
            }
        }
    }
}
