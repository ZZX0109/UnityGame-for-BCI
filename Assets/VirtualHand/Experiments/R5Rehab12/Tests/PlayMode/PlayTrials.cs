using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Neuralife.Rehab.Tests
{
    public class PlayTrials
    {
        [UnityTest] public IEnumerator StartStopResetAndExit()
        {
            foreach(var id in Catalog.All.Keys)
            {
                var go=new GameObject(id);
                var view=go.AddComponent<RehabView>();view.module=id;view.SaveReports=false;
                yield return null;
                try
                {
                    Assert.AreEqual(id,view.Current.Id);
                    view.Send("stop");view.Send("confirm");Assert.IsTrue(view.Current.Locked);
                    view.ResetTrial();
                    Assert.IsFalse(view.Current.Locked);
                    view.Current.Playback=true;
                    foreach(var key in Catalog.Keys(view.Current.Demo))view.Send(key);
                    Assert.IsTrue(view.Current.Done,id+" "+view.Current.Reason);
                    view.ResetTrial(); view.Send("exit");Assert.IsTrue(view.Current.Locked);
                }
                finally { Object.Destroy(go); }
                yield return null;
            }
        }
    }
}
