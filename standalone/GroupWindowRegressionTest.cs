using System.Text.Json;
namespace WzdCaptions;

/// <summary>Pure session-state regressions; no service, visible window or user files.</summary>
public static class GroupWindowRegressionTest {
    static SessionSource Source(string id,bool connected=false,bool stopped=false,bool work=false)=>new(id,connected,stopped,work);
    static void Check(bool condition,string message){if(!condition)throw new Exception(message);}
    public static void Run(){
        var legacy=JsonSerializer.Deserialize<UiState>("""{"Modes":{"old-video":"加入总窗","fixed-live":"独立悬浮窗","hidden-old":"隐藏"},"Styles":{"old-video":{"Size":33,"Color":"#FF88CCFF"}},"GroupStyle":{"Size":27,"Width":940}}""")!;
        var savedBefore=JsonSerializer.Serialize(legacy);
        var session=new SessionWindows();
        Check(!session.IsInitialized&&session.CurrentIds.Count==0&&session.GroupIds.Count==0,"A fresh application session was not empty");

        // Restoring saved tasks and their old display choices must not select them.
        session.Observe(new[]{Source("old-video"),Source("fixed-live"),Source("hidden-old"),Source("stopped-old",stopped:true)});
        Check(session.IsInitialized&&session.GroupIds.Count==0,"Restored tasks automatically joined the combined window");
        Check(!session.IsCurrent("old-video")&&!session.CanChoose("old-video"),"An idle historical task was treated as a current source");
        Check(!session.JoinGroup("old-video")&&!session.JoinGroup("missing"),"An old or unknown task could join without becoming current");

        // Automatic reconnect is a current input, but selection is still explicit.
        session.Observe(new[]{Source("old-video",connected:true),Source("fixed-live"),Source("hidden-old"),Source("stopped-old",stopped:true)});
        Check(session.IsCurrent("old-video")&&session.CanChoose("old-video"),"A real audio connection did not make a restored source eligible");
        Check(session.GroupIds.Count==0,"Connecting a source automatically selected it");
        Check(session.JoinGroup("old-video"),"Explicitly joining a current source failed");
        session.JoinGroup("old-video");
        Check(session.GroupIds.Count==1&&session.GroupIds.Contains("old-video"),"Duplicate webpage identity created duplicate combined-window members");

        // A temporary disconnect/pause does not erase the user's selection in this run.
        session.Observe(new[]{Source("old-video"),Source("fixed-live"),Source("hidden-old"),Source("stopped-old",stopped:true)});
        Check(session.IsCurrent("old-video")&&session.GroupIds.Contains("old-video"),"A transient disconnect erased the current session choice");
        session.Observe(new[]{Source("old-video",connected:true),Source("fixed-live"),Source("hidden-old"),Source("stopped-old",stopped:true)});
        Check(session.GroupIds.Count==1,"Reconnect duplicated or lost a combined member");

        // Later new inputs, including already-finished file imports, are eligible only.
        session.Observe(new[]{Source("old-video",connected:true),Source("fixed-live"),Source("hidden-old"),Source("stopped-old",stopped:true),Source("new-video"),Source("new-job",work:true)});
        Check(session.CanChoose("new-video")&&session.CanChoose("new-job"),"A source created during this run was not available for manual choice");
        Check(session.GroupIds.Count==1,"A new source joined the combined window by default");
        Check(session.JoinGroup("new-video")&&session.GroupIds.Count==2,"Joining a second input replaced the first one");
        session.LeaveGroup("new-video");
        Check(!session.GroupIds.Contains("new-video")&&session.CanChoose("new-video"),"Leaving the combined window removed the task itself");
        session.JoinGroup("new-video");session.ClearGroup();
        Check(session.GroupIds.Count==0&&session.CanChoose("old-video")&&session.CanChoose("new-video"),"Clearing the combined window removed current inputs or history");

        // Stop/remove is deliberate; later reopening requires selecting it again.
        session.JoinGroup("new-video");
        session.Observe(new[]{Source("old-video",connected:true),Source("fixed-live"),Source("hidden-old"),Source("new-video",stopped:true)});
        Check(!session.GroupIds.Contains("new-video")&&!session.CanChoose("new-video"),"A stopped source remained selected/eligible");
        Check(!session.JoinGroup("new-video"),"A stopped source was accepted into the combined window");
        session.Observe(new[]{Source("old-video",connected:true),Source("fixed-live"),Source("hidden-old"),Source("new-video",connected:true)});
        Check(session.CanChoose("new-video")&&!session.GroupIds.Contains("new-video"),"Resuming a deliberately stopped source automatically restored selection");
        session.JoinGroup("new-video");session.Remove("new-video");
        Check(!session.IsCurrent("new-video")&&!session.GroupIds.Contains("new-video"),"Removing a source left runtime window membership behind");
        session.Observe(new[]{Source("old-video",connected:true),Source("fixed-live"),Source("hidden-old"),Source("new-video",connected:true)});
        Check(session.CanChoose("new-video")&&!session.GroupIds.Contains("new-video"),"Recreating the same stable ID reused stale window membership");
        session.JoinGroup("new-video");
        session.Observe(new[]{Source("old-video",connected:true),Source("fixed-live"),Source("hidden-old")});
        Check(!session.IsCurrent("new-video")&&!session.GroupIds.Contains("new-video"),"A source absent from the server snapshot was not pruned");

        // Explicit imports may occur before the first normal server poll.
        var early=new SessionWindows();early.MarkCurrent("imported-now");
        early.Observe(new[]{Source("old-file"),Source("imported-now")});
        Check(early.CanChoose("imported-now")&&!early.CanChoose("old-file"),"First-poll baseline lost an explicitly created import or included old files");
        Check(early.GroupIds.Count==0&&early.JoinGroup("imported-now"),"A new import was automatically selected or could not be manually selected");

        // A new app session never restores memberships, even if the same browser reconnects.
        session.JoinGroup("old-video");
        Check(JsonSerializer.Serialize(legacy)==savedBefore,"Session choices changed saved display preferences or styles");
        var roundTrip=JsonSerializer.Deserialize<UiState>(JsonSerializer.Serialize(legacy))!;
        var restarted=new SessionWindows();restarted.Observe(new[]{Source("old-video",connected:true),Source("fixed-live",connected:true)});
        Check(restarted.GroupIds.Count==0&&restarted.CanChoose("old-video"),"Restart restored old combined-window membership");
        Check(roundTrip.Modes["fixed-live"]=="独立悬浮窗"&&roundTrip.Styles["old-video"].Size==33&&roundTrip.GroupStyle.Width==940,"Restart handling damaged independent preferences or caption styles");

        Console.WriteLine("PASS fresh combined-window session, ignored legacy group choices, explicit joining, stable-ID deduplication, transient reconnect, stop/remove pruning, early import eligibility, restart reset and unchanged saved preferences/styles. Pure state and JSON checks; no visible window, service or user file used.");
    }
}
