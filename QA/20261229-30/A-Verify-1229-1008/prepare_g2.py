from pathlib import Path
import hashlib,subprocess
ev=Path(__file__).resolve().parent
opt=ev.parent/'Opt'
g2=opt/'Assets/VirtualHand/Experiments/InspireG2'
p=g2/'Runtime/BenchView.cs'
t=g2/'Tests/EditMode/HandSyncChecks.cs'
patch=(ev/'Pending/B641266c5-editor.patch').read_text('utf8')
guard=patch.split('+        static byte[] Geometry()',1)[1].split('+#if UNITY_EDITOR',1)[1].split('+#endif',1)[0]
guard='\n'.join(x[1:] for x in guard.splitlines() if x.startswith('+'))
guard=guard[guard.index('            if(!string.IsNullOrWhiteSpace'):].rstrip()
assert '35979488' in guard and '255834CC' in guard
loader='''#if UNITY_EDITOR
        // B 641266c5. Local validation only, never copy the model to Resources.
        static byte[] ReadEditorGeometry(string path)
        {
'''+guard+'''
            return null;
        }
#endif
'''
original=p.read_text('utf8')
marker='        public BenchView(Transform root,Camera camera,Mechanism m)'
code=original.replace(marker,loader+marker)
start=code.index('            var asset=Resources.Load<TextAsset>("G2Geometry");')
end=code.index('                var mat=link.link.Contains("sensor")',start)
body=code[start:end]
code=code[:start]+'''            var asset=Resources.Load<TextAsset>("G2Geometry");detailed=asset;
#if UNITY_EDITOR
            var local=asset?null:ReadEditorGeometry(Environment.GetEnvironmentVariable("NEURALIFE_G2_GEOMETRY"));
            detailed|=local!=null;
            using(var b=detailed?new BinaryReader(new MemoryStream(asset?asset.bytes:local,false)):null)
#else
            using(var b=asset?new BinaryReader(new MemoryStream(asset.bytes)):null)
#endif
            for(int i=0;i<32;i++)
            {
                var link=m.nodes[i];
                Mesh mesh=detailed?Read(b):null;
'''+code[end:]
assert code.count('ReadEditorGeometry')==2
test=t.read_text('utf8')
marker='        [Test] public void NamedChannels()'
block=r'''        [Test] public void EditorGeometryRequiresAnApprovedLocalRevision()
        {
            // Use an explicit path rather than changing the process-wide environment.
            var method=typeof(BenchView).GetMethod("ReadEditorGeometry",
                System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic);
            Assert.NotNull(method);
            var read=(Func<string,byte[]>)Delegate.CreateDelegate(typeof(Func<string,byte[]>),method);
            Assert.IsNull(read(null));
            Assert.IsNull(read("  "));
            Assert.Throws<System.IO.InvalidDataException>(()=>read("G2Geometry.bytes"));
            Assert.Throws<System.IO.InvalidDataException>(()=>read(@"\\server\share\G2Geometry.bytes"));
            Assert.Throws<System.IO.InvalidDataException>(()=>read("//server/share/G2Geometry.bytes"));
            var dir=System.IO.Path.Combine(Application.temporaryCachePath,"G2-local-"+Guid.NewGuid().ToString("N"));
            var file=System.IO.Path.Combine(dir,"G2Geometry.bytes");
            Assert.Throws<System.IO.InvalidDataException>(()=>read(file+".invalid"));
            System.IO.Directory.CreateDirectory(dir);
            try
            {
                using(var payload=System.IO.File.Create(file))payload.SetLength(1);
                StringAssert.Contains("size",Assert.Throws<System.IO.InvalidDataException>(()=>read(file)).Message);
                using(var payload=System.IO.File.Create(file))payload.SetLength(35979488);
                StringAssert.Contains("revision",Assert.Throws<System.IO.InvalidDataException>(()=>read(file)).Message);
            }
            finally
            {
                System.IO.File.Delete(file);
                System.IO.Directory.Delete(dir);
            }
        }

'''
assert marker in test
for file,new in [(p,code),(t,test.replace(marker,block+marker))]:
 dest=ev/'Pending'/('candidate-'+file.name)
 assert not dest.exists()
 dest.write_text(new,encoding='utf8',newline='\n')
 print(file.name,hashlib.sha256(file.read_bytes()).hexdigest(),hashlib.sha256(dest.read_bytes()).hexdigest())
