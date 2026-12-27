using System;
using System.IO;
using System.Collections.Generic;
using Neuralife.R4Interaction;

partial class Check
{
    // A file blocks only the snapshots subdirectory. The queue remains live
    // through restarts, feedback stops and changes of hand, layout and tool.
    sealed class RetryBatch
    {
        readonly ExportQueue queue=new ExportQueue();
        readonly string root, blocker;
        readonly HashSet<string> published=new HashSet<string>();
        string conflict;
        int copies, trials;

        public RetryBatch(string temp)
        {
            root=Path.Combine(temp,"retry");
            Directory.CreateDirectory(root);
            blocker=Path.Combine(root,"snapshots");
            File.WriteAllText(blocker,"keep snapshots");
        }

        static void Fails(Action write)
        {
            try { write(); }
            catch(Exception ex) when(ex is IOException || ex is UnauthorizedAccessException) { return; }
            throw new Exception("expected blocked output");
        }

        public void Save(Trace trial,int step)
        {
            int sequence=trial.Sequence;
            Fails(()=>queue.SaveSnapshot(trial,step,root));
            copies++;
            Expect(queue.SnapshotCount==copies && queue.TrialCount==trials && trial.Sequence==sequence,
                "failed copy not retained independently of the live trial");
        }

        public void End(Trace trial)
        {
            queue.Add(trial);
            trials++;
            bool duplicate=false;
            try { queue.Add(trial); }
            catch(InvalidOperationException) { duplicate=true; }
            Expect(duplicate && queue.Count==copies+trials,"duplicate final cannot displace pending snapshots");
            if(conflict!=null) return;
            conflict=Path.Combine(root,trial.Id);
            File.WriteAllText(conflict,"keep trial");
        }

        public void Recover(int expectedCopies,int expectedTrials)
        {
            void Publish(string path) => Expect(published.Add(path),"replayed a completed export");
            Fails(()=>queue.Flush(root,Publish));
            Expect(queue.SnapshotCount==copies && queue.TrialCount==1 && published.Count==trials-1,
                "one conflicting final should not starve other trials");
            Fails(()=>queue.Flush(root,Publish));
            Expect(File.ReadAllText(blocker)=="keep snapshots" && File.ReadAllText(conflict)=="keep trial",
                "overwrote an unrelated file");
            File.Move(blocker,blocker+".bak");
            Fails(()=>queue.Flush(root,Publish));
            Expect(queue.Count==1 && queue.SnapshotCount==0 && published.Count==trials-1+copies,
                "restoring the snapshot directory should release just the pending copies");
            File.Move(conflict,conflict+".bak");
            queue.Flush(root,Publish);
            queue.Flush(root,Publish);
            Expect(queue.Count==0 && published.Count==copies+trials &&
                   copies==expectedCopies && trials==expectedTrials,
                "incomplete recovery or duplicate notification");
            Expect(Directory.GetDirectories(root,".partial-*",SearchOption.AllDirectories).Length==0,
                "orphaned temporary export after retry");
        }
    }
}
