namespace WzdCaptions;

public readonly record struct SessionSource(string Id,bool Connected,bool Stopped,bool HasCurrentWork);

// Display membership belongs to this application run, independently of saved ASR/history tasks.
public sealed class SessionWindows {
    readonly HashSet<string> known=new(),current=new(),group=new(),stopped=new();
    public bool IsInitialized{get;private set;}
    public IReadOnlyCollection<string> CurrentIds=>current;
    public IReadOnlyCollection<string> GroupIds=>group;
    public void Observe(IEnumerable<SessionSource> sources){
        var rows=sources.ToArray();var present=rows.Select(x=>x.Id).ToHashSet();
        if(!IsInitialized){known.UnionWith(present);IsInitialized=true;}
        stopped.Clear();
        foreach(var source in rows){
            if(source.Stopped)stopped.Add(source.Id);
            if((source.Connected&&!source.Stopped)||source.HasCurrentWork||!known.Contains(source.Id))current.Add(source.Id);
            known.Add(source.Id);
        }
        current.RemoveWhere(id=>!present.Contains(id));
        group.RemoveWhere(id=>!present.Contains(id)||stopped.Contains(id));
    }
    public void MarkCurrent(string id)=>current.Add(id);
    public bool IsCurrent(string id)=>current.Contains(id);
    public bool CanChoose(string id)=>current.Contains(id)&&!stopped.Contains(id);
    public bool JoinGroup(string id)=>CanChoose(id)&&group.Add(id);
    public void LeaveGroup(string id)=>group.Remove(id);
    public void ClearGroup()=>group.Clear();
    public void Remove(string id){group.Remove(id);current.Remove(id);stopped.Remove(id);}
}
