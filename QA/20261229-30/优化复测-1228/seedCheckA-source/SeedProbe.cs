#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Xml;
using NUnit.Framework;
using NUnit.Framework.Interfaces;
using NUnit.Framework.Internal;
using UnityEngine.TestRunner;

[assembly: TestRunCallback(typeof(Neuralife.Replay.CaseSeedInputs))]

namespace Neuralife.Replay
{
    // Editor-only replay, keyed per suite because case names repeat across suites.
    public sealed class CaseSeedInputs : ITestRunCallback
    {
        internal static readonly Dictionary<string,int> Inputs = new Dictionary<string,int>(StringComparer.Ordinal);

        public void RunStarted(ITest root)
        {
            Inputs.Clear();
            string path = Environment.GetEnvironmentVariable("NL_CASE_SEED_XML");
            if (string.IsNullOrEmpty(path)) return;
            using (var reader = XmlReader.Create(path, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null }))
                while (reader.Read())
                    if (reader.NodeType == XmlNodeType.Element && reader.Name == "test-case")
                        Inputs.Add(reader.GetAttribute("fullname"), int.Parse(reader.GetAttribute("seed"), CultureInfo.InvariantCulture));
            int assigned = Apply(root);
            UnityEngine.Debug.Log($"[CaseSeedInputs] prepared {assigned}/{Inputs.Count}");
        }

        static int Apply(ITest node)
        {
            if (!node.IsSuite)
            {
                if (!(node is NUnit.Framework.Internal.Test test) || !Inputs.TryGetValue(node.FullName, out int seed)) return 0;
                test.Seed = seed;
                return 1;
            }
            int count = 0;
            foreach (var child in node.Tests) count += Apply(child);
            return count;
        }

        public void TestStarted(ITest test) {}
        public void TestFinished(ITestResult result) {}
        public void RunFinished(ITestResult result) {}
    }

    public class SeedProbe
    {
        [Test]
        public void CheckReplayRandomStream()
        {
            var ctx = TestContext.CurrentContext;
            Assert.True(CaseSeedInputs.Inputs.TryGetValue(ctx.Test.FullName, out int seed), "No seed input");
            var actual = ctx.Random;
            Assert.NotNull(actual, "No NUnit random stream supplied by this Unity runner");
            var expected = new Randomizer(seed);
            for (int i=0; i<16; i++) Assert.AreEqual(expected.Next(), actual.Next());
        }
    }
}
#endif
