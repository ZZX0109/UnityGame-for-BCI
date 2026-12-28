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
        int copies, trials, savedCopies, savedTrials, partials;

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
            Expect(queue.SnapshotCount==copies-savedCopies && queue.TrialCount==trials-savedTrials &&
                trial.Sequence==sequence,
                "failed copy not retained independently of the live trial");
        }

        public void End(Trace trial)
        {
            queue.Add(trial);
            trials++;
            bool duplicate=false;
            try { queue.Add(trial); }
            catch(InvalidOperationException) { duplicate=true; }
            Expect(duplicate && queue.Count+published.Count==copies+trials,
                "duplicate final cannot displace pending snapshots");
            if(conflict!=null) return;
            conflict=Path.Combine(root,trial.Id);
            File.WriteAllText(conflict,"keep trial");
        }

        void Publish(string path)
        {
            Expect(published.Add(path) && File.Exists(Path.Combine(path,"events.jsonl")) &&
                File.Exists(Path.Combine(path,"feedback.jsonl")),"duplicate or premature export notification");
            if(Path.GetDirectoryName(path)==root) savedTrials++;
            else savedCopies++;
        }

        void Unblock()
        {
            File.Move(blocker,blocker+".bak");
            if(Directory.Exists(blocker+".saved")) Directory.Move(blocker+".saved",blocker);
        }

        void Block()
        {
            Directory.Move(blocker,blocker+".saved");
            File.Move(blocker+".bak",blocker);
        }

        // A new click can succeed before the user retries the older captures.
        public void SaveAhead(Trace trial,int step)
        {
            Unblock();
            int pending=queue.SnapshotCount, sequence=trial.Sequence;
            string path=queue.SaveSnapshot(trial,step,root);
            Expect(pending>=4 && pending==queue.SnapshotCount && sequence==trial.Sequence &&
                File.Exists(Path.Combine(path,"events.jsonl")) && File.Exists(Path.Combine(path,"feedback.jsonl")),
                "immediate save changed the live trial or drained older snapshots");
            Block();
        }

        // Retry from a save notification while the first archive is still
        // blocked. The active trial will save again after feedback stops.
        public void Partial()
        {
            Unblock();
            bool retried=false;
            Fails(()=>queue.Flush(root,path=>{
                Publish(path);
                if(retried) return;
                retried=true;
                Fails(()=>queue.Flush(root,Publish));
            }));
            Expect(retried && queue.Count==1 && queue.TrialCount==1 && savedTrials==trials-1 &&
                savedCopies==copies && File.ReadAllText(conflict)=="keep trial","partial retry lost work");
            Block();
            partials++;
        }

        public void Recover(int expectedCopies,int expectedTrials,int expectedPartials=0)
        {
            Fails(()=>queue.Flush(root,Publish));
            Expect(queue.SnapshotCount==copies-savedCopies && queue.TrialCount==1 && savedTrials==trials-1,
                "one conflicting final should not starve other trials");
            Fails(()=>queue.Flush(root,Publish));
            Expect(File.ReadAllText(blocker)=="keep snapshots" && File.ReadAllText(conflict)=="keep trial",
                "overwrote an unrelated file");
            Unblock();
            Fails(()=>queue.Flush(root,Publish));
            Expect(queue.Count==1 && queue.SnapshotCount==0 && published.Count==trials-1+copies,
                "restoring the snapshot directory should release just the pending copies");
            File.Move(conflict,conflict+".bak");
            queue.Flush(root,Publish);
            queue.Flush(root,Publish);
            Expect(queue.Count==0 && published.Count==copies+trials &&
                   copies==expectedCopies && trials==expectedTrials && partials==expectedPartials,
                "incomplete recovery or duplicate notification");
            Expect(Directory.GetDirectories(root,".partial-*",SearchOption.AllDirectories).Length==0,
                "orphaned temporary export after retry");
        }
    }
}
