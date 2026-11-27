namespace StickyCheck;

public sealed class TextSpan
{
    public string Text { get; init; } = "";
    public bool Bold { get; init; }
    public bool Italic { get; init; }
}

public abstract class RowModel
{
    public List<TextSpan> Spans { get; init; } = new();
    public string Plain { get; init; } = "";
}

public sealed class HeaderRowModel : RowModel { }

public sealed class DetailRowModel : RowModel { }

public sealed class TodoRowModel : RowModel
{
    public string NoteId { get; init; } = "";
    public string NoteTitle { get; init; } = "";
    public string Section { get; init; } = "";
    public string Key { get; init; } = "";
    public bool Done { get; set; }
    public long DoneAt { get; set; }
}

public sealed class NoteCardModel
{
    public string Id { get; init; } = "";
    public string Title { get; init; } = "";
    public string Theme { get; init; } = "Yellow";
    public long UpdatedAt { get; init; }
    public List<RowModel> Rows { get; init; } = new();
    public List<TodoRowModel> Todos { get; init; } = new();
}

public sealed class Snapshot
{
    public bool Ok { get; init; } = true;
    public string? Error { get; init; }
    public DateTime ReadAt { get; init; } = DateTime.Now;
    public List<NoteCardModel> Notes { get; init; } = new();

    public IEnumerable<TodoRowModel> AllTodos => Notes.SelectMany(n => n.Todos);
    public int TotalCount => AllTodos.Count();
    public int DoneCount => AllTodos.Count(t => t.Done);
}
