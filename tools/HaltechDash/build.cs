// HaltechDash: a Haltech iC-7 page (1280x720) as the digital dash of a Forza Motorsport 4 car, made from the game's own FLM09 dash. See README.md.
//   build <game>\Media\cars\CHE_55_FLM09_10.zip <png folder> <out folder> <texconv.exe> [car, default TOY_SupraRZ_98]
using System; using System.Collections.Generic; using System.Drawing; using System.IO; using System.Linq; using ForzaStudio;
using E=ForzaStudio.AnarkBgf.ElementType; using N=ForzaStudio.AnarkDash.Node; using T=ForzaStudio.AnarkFbf.RecordType;
static class Build {
 static string Car="TOY_SUPRARZ_98"; static string Pre { get { return "GAME:\\MEDIA\\CARS\\"+Car+"\\DIGITALGAUGE\\"; } }
 static AnarkDash d; static AnarkBgf b { get { return d.Bgf; } }
 static uint Bits(float f){ return BitConverter.ToUInt32(BitConverter.GetBytes(f),0); }
 static uint HF(string n){ return AnarkBgf.HashName(n)|(3u<<27); }
 static void W32(byte[] x,int o,uint v){ x[o]=(byte)(v>>24); x[o+1]=(byte)(v>>16); x[o+2]=(byte)(v>>8); x[o+3]=(byte)v; }
 static void Check(bool ok,string m){ if(!ok) throw new Exception(m); }
 static N Path(string p){ var r=d.Nodes.Where(n=>n.Record!=null&&d.PathOf(n)=="parent.Layer"+(p==""?"":"."+p)).ToList(); Check(r.Count==1,p+": "+r.Count+" matches"); return r[0]; }
 static N Kid(N n,string name){ var r=n.Children.Where(c=>c.Name==name).ToList(); Check(r.Count==1,n.Name+"/"+name+": "+r.Count); return r[0]; }
 static N ById(uint id){ return d.Nodes.First(n=>n.Record!=null&&n.Element.Id==id); }
 static void Drop(N n){ Check(d.Remove(n),"remove "+n.Name+": "+d.Blocked); }
 static void DropPath(string p){ Drop(Path(p)); }
 static void Rename(N n,string name){ n.Record.Name=name; n.Element.Hash=AnarkBgf.HashFull(n.Record.Type==T.Image&&name.EndsWith(".TGA")?name.Substring(0,name.Length-4):name); }
 // a transform value in both places the files keep it
 static void Put(N n,string name,float v){ var p=n.Element.Find(name); if(p!=null) p.Float=v; if(n.Base!=null){ string[] g={"position","rotation","scale","pivot"}; int dot=name.IndexOf('.'); if(dot>0) n.Base.Values[Array.IndexOf(g,name.Substring(0,dot))*3+name[dot+1]-'x']=v; else n.Base.Values[18]=v/100; } }
 static void Pos(N n,float x,float y,float z){ Put(n,"position.x",x); Put(n,"position.y",y); Put(n,"position.z",z); }
 static void Scale(N n,float x,float y){ Put(n,"scale.x",x); Put(n,"scale.y",y); }
 static void Picture(N model,string tex,float w,float h){ var m=AnarkDash.MaterialOf(model); var i=AnarkDash.ImageOf(m); string f=("SRZ98_"+tex).ToUpperInvariant()+".TGA"; i.Record.Path=Pre+f; Rename(i,f); for(int k=0;k<4;k++) W32(m.Record.Body,k*4,Bits(1)); Scale(model,w/100,h/100); }
 static void Flat(N model,Color c,float w,float h){ Check(d.SetColor(model,c),"colour "+model.Name); Scale(model,w/100,h/100); }
 static N Dup(N n,string name){ var r=d.Duplicate(n,name,false); Check(r!=null,"duplicate "+n.Name+": "+d.Blocked); return r; }
 static void Text(N n,string text,float size,float sx,int align,Color c,float x,float y,float z){ Check(d.SetText(n,text)&&d.SetFont(n,"dg1_arial bold")&&d.SetColor(n,c),"text "+n.Name); n.Record.Font="dg1_arial bold"; n.Element.Find("size").Float=size; n.Element.Find("horzalign").Value=(uint)align; var tr=n.Element.Find("tracking"); if(tr!=null) tr.Float=0; W32(n.Record.TextTail,0,(uint)size); W32(n.Record.TextTail,4,(uint)align); W32(n.Record.TextTail,16,0); W32(n.Record.TextTail,20,0); Scale(n,sx,1); Pos(n,x,y,z); }

 // ---- tracks: slide references as objects, so tracks can be added and taken away ----
 static Dictionary<AnarkBgf.SlideEntry,List<KeyValuePair<uint,object>>> Bind(){ var r=new Dictionary<AnarkBgf.SlideEntry,List<KeyValuePair<uint,object>>>(); foreach(var s in b.Slides) foreach(var e in s.Entries) r[e]=e.Refs.Select(x=>new KeyValuePair<uint,object>(x&0xFFFF0000,(x>>24)==0?(object)b.AnimationTracks[(int)(x&0xFFFF)]:(object)(x&0xFFFF))).ToList(); return r; }
 static void Unbind(Dictionary<AnarkBgf.SlideEntry,List<KeyValuePair<uint,object>>> r,List<AnarkBgf.Track> all){ b.AnimationTracks=all.Select((t,i)=>new{t,i}).OrderBy(x=>x.t.Element).ThenBy(x=>x.i).Select(x=>x.t).ToList(); var at=new Dictionary<AnarkBgf.Track,int>(); for(int i=0;i<b.AnimationTracks.Count;i++) at[b.AnimationTracks[i]]=i; foreach(var kv in r){ kv.Key.Refs=new List<uint>(); foreach(var p in kv.Value){ var t=p.Value as AnarkBgf.Track; if(t==null) kv.Key.Refs.Add(p.Key|(uint)p.Value); else if(at.ContainsKey(t)) kv.Key.Refs.Add(p.Key|(uint)at[t]); } } }
 // linear x, y, z tracks of one property of n over its gauge's PROGRESS slide, in place of every track n had
 static void Drive(N n,string prop,float[] from,float[] to){ var owner=AnarkDash.OwnerOf(n); var slides=b.SlidesOf(owner.Index); Check(slides.Count==2&&slides[0].Label=="Master Slide"&&slides[1].Label=="PROGRESS","slides of "+owner.Name); uint end=slides[1].Duration; var r=Bind(); var all=b.AnimationTracks.Where(t=>t.Element!=n.Index).ToList(); var es=slides.Select(s=>s.Entries.First(e=>e.Index==n.Index)).ToArray(); es[1].Items.RemoveAll(i=>(i[0]>>27)==3);
  for(int k=0;k<3;k++){ uint h=HF(prop+"."+(char)('x'+k)); float a=from[k],z=to[k]; float last=prop=="rotation"?(float)(-Math.PI/180):-1f; var t=new AnarkBgf.Track{Element=n.Index,Hash=b.AnimationTracks[0].Hash&0xF8000000|(h&0x07FFFFFF),Type=256,Keys=new uint[]{0,Bits(a),0,Bits(a+(z-a)/3),0,Bits(a+(z-a)*2/3),end,Bits(z),0,Bits(last),0,Bits(last)}}; all.Add(t); r[es[0]].Add(new KeyValuePair<uint,object>(0,t)); r[es[1]].Add(new KeyValuePair<uint,object>(0x10000,t)); es[1].Items.Add(new uint[]{h,Bits(a)}); Put(n,prop+"."+(char)('x'+k),a); }
  Unbind(r,all); }

 // ---- a gauge with its behaviour, tracks and slides, copied right after the original ----
 static N Clone(N g,string name){ int first=g.Index,count=d.Subtree(g).Count,at=first+count; uint id=d.Fbf.Records.Max(x=>x.Id); int scene=AnarkDash.OwnerOf(g.Parent).Index,par=g.Parent.Index; Check(!b.EventGroups.Any(x=>x.Owner>=first&&x.Owner<at),"events in "+g.Name);
  var r=Bind(); var add=new List<AnarkBgf.Element>(); var ids=new Dictionary<uint,uint>(); var recs=new List<KeyValuePair<int,AnarkFbf.Record>>();
  for(int i=first;i<at;i++){ var o=b.Elements[i]; var c=o.Copy(); c.Parent=i==first?par:o.Parent-first+at; foreach(var p in c.Properties) if(p.Kind==AnarkBgf.ValueKind.String){ b.Strings.Add(b.Strings[(int)p.Value]); p.Value=(uint)b.Strings.Count-1; }
   if(o.Type!=E.Behaviour){ c.Id=++id; ids[o.Id]=id; var rec=d.Fbf.Find(o.Id); var q=rec.Copy(); q.Id=id; if(i==first){ q.Name=name; c.Hash=AnarkBgf.HashFull(name); } if(q.Type==T.Image) q.Owner=ids[rec.Owner]; if(q.Type==T.Material) AnarkFbf.SetModelOf(q,ids[AnarkFbf.ModelOf(rec)]); if(q.Type==T.Model) W32(q.Body,0,(uint)d.Fbf.CloneMesh(d.Fbf,AnarkFbf.MeshOf(rec))); recs.Add(new KeyValuePair<int,AnarkFbf.Record>(d.Fbf.Records.IndexOf(rec),q)); }
   add.Add(c); }
  d.Fbf.Records.InsertRange(d.Fbf.Records.IndexOf(g.Record)+1,recs.OrderBy(x=>x.Key).Select(x=>x.Value)); d.Fbf.RepackMeshes();
  var map=new Dictionary<uint,AnarkBsg.Node>(); for(int i=first;i<at;i++){ var o=b.Elements[i]; if(o.Type==E.Behaviour) continue; if(o.Type==E.Material||o.Type==E.Image){ d.Bsg.AddToTable(ids[o.Id],(byte)(o.Type==E.Material?6:7)); continue; } var s=d.Bsg.Find(o.Id); var c=s.Copy(); c.Id=ids[o.Id]; map[o.Id]=c; if(i!=first) c.Parent=d.Bsg.Nodes.IndexOf(map[d.Bsg.Nodes[s.Parent].Id]); d.Bsg.Nodes.Add(c); }
  var srcSlides=b.SlidesOf(first); var decl=b.Declared.Where(x=>x.Element>=first&&x.Element<at).ToList(); Check(decl.All(x=>x.Strings.Count==0),"declared events");
  b.InsertElements(at,add); int off=at-first;
  foreach(var x in decl) b.Declared.Insert(b.Declared.FindLastIndex(y=>y.Element<x.Element+off)+1,new AnarkBgf.DeclaredEvents{Element=x.Element+off});
  b.AddToSlides(scene,at,first); foreach(var s in b.SlidesOf(scene)) r[s.Entries.First(x=>x.Index==at)]=new List<KeyValuePair<uint,object>>();
  var all=b.AnimationTracks.ToList(); var tm=new Dictionary<object,AnarkBgf.Track>(); foreach(var t in b.AnimationTracks.Where(t=>t.Element>=first&&t.Element<at)){ var c=t.Copy(); c.Element+=off; tm[t]=c; all.Add(c); }
  int sAt=b.Slides.IndexOf(srcSlides.Last())+1; foreach(var s in srcSlides){ var c=new AnarkBgf.Slide{Name=(byte[])s.Name.Clone(),Duration=s.Duration}; foreach(var e in s.Entries){ var q=new AnarkBgf.SlideEntry{Index=e.Index+(uint)off,Flag=e.Flag}; foreach(var it in e.Items) q.Items.Add((uint[])it.Clone()); r[q]=r[e].Select(p=>new KeyValuePair<uint,object>(p.Key,tm[p.Value])).ToList(); c.Entries.Add(q); } b.Slides.Insert(sAt++,c); }
  Unbind(r,all); b.UpdateHeader(); d=new AnarkDash(d.Fbf,d.Bgf,d.Bsg); return ById(ids[g.Element.Id]); }

 // ---- values made from the rpm: the game gives no oil / water / battery figures (19/12/2026) ----
 const float TMax=4600f/9000f;   // rpm -> time in METER_TACH's PROGRESS slide
 static uint[] Keys(List<float[]> k){ var r=new List<uint>(); for(int i=0;i<k.Count;i++){ float v=k[i][1]; bool end=i==k.Count-1; float z=end?0:k[i+1][1]; r.AddRange(new uint[]{(uint)k[i][0],Bits(v),0,Bits(end?-1:v+(z-v)/3),0,Bits(end?-1:v+(z-v)*2/3)}); } return r.ToArray(); }
 // one opacity track over the PROGRESS slide, in place of every track n had
 static void Fade(N n,List<float[]> k){ var owner=AnarkDash.OwnerOf(n); var slides=b.SlidesOf(owner.Index); var r=Bind(); var all=b.AnimationTracks.Where(t=>t.Element!=n.Index).ToList(); var es=slides.Select(s=>s.Entries.First(e=>e.Index==n.Index)).ToArray(); Check(es.Length==2&&es.All(e=>e.Refs.Count==0),"fresh text "+n.Name); uint h=HF("opacity");
  var t2=new AnarkBgf.Track{Element=n.Index,Hash=b.AnimationTracks[0].Hash&0xF8000000|(h&0x07FFFFFF),Type=256,Keys=Keys(k)}; all.Add(t2); r[es[0]].Add(new KeyValuePair<uint,object>(0,t2)); r[es[1]].Add(new KeyValuePair<uint,object>(0x10000,t2)); es[1].Items.Add(new uint[]{h,Bits(k[0][1])}); Put(n,"opacity",k[0][1]); Unbind(r,all); }
 // a copy of a text as the last child of a group of another gauge
 static N AddText(N group,N like,string name){ int at=group.Index+d.Subtree(group).Count; uint id=d.Fbf.Records.Max(x=>x.Id)+1; var c=like.Element.Copy(); c.Parent=group.Index; c.Id=id; c.Hash=AnarkBgf.HashFull(name); foreach(var p in c.Properties) if(p.Kind==AnarkBgf.ValueKind.String){ b.Strings.Add(b.Strings[(int)p.Value]); p.Value=(uint)b.Strings.Count-1; }
  var q=like.Record.Copy(); q.Id=id; q.Name=name; d.Fbf.Records.Insert(d.Fbf.Records.IndexOf(group.Record),q); var bn=like.Base.Copy(); bn.Id=id; bn.Parent=d.Bsg.Nodes.IndexOf(group.Base); d.Bsg.Nodes.Add(bn); int own=AnarkDash.OwnerOf(group).Index,gi=group.Index; b.InsertElements(at,new List<AnarkBgf.Element>{c}); b.AddToSlides(own,at,gi); b.UpdateHeader(); d=new AnarkDash(d.Fbf,d.Bgf,d.Bsg); return ById(id); }
 // one text per value, each lit only in its own range of rpm
 static int Number(string name,uint like,Func<float,float> f,float step,string fmt,float size,float sx,int align,Color c,float x,float y){ int count=0; float from=0; int cur=(int)Math.Round(f(0)/step); for(int rpm=10;rpm<=9010;rpm+=10){ int v=rpm>9000?int.MinValue:(int)Math.Round(f(rpm)/step); if(v==cur) continue; float a=(float)Math.Round(from*TMax),z=(float)Math.Round(rpm*TMax); bool first=from==0,last=rpm>9000; var k=new List<float[]>();
   if(first) k.Add(new float[]{0,100}); else { k.Add(new float[]{0,0}); k.Add(new float[]{a-1,0}); k.Add(new float[]{a+1,100}); } if(!last){ k.Add(new float[]{z-1,100}); k.Add(new float[]{z+1,0}); }
   string s=(cur*step).ToString(fmt,System.Globalization.CultureInfo.InvariantCulture).Replace('.',','); var n=AddText(Path("METER_TACH.Group"),ById(like),name+"_"+count); At(n,s,size,sx,align,c,x,y); Put(n,"position.y",n.Element.Find("position.y").Float+40); Put(n,"position.z",-20); Fade(n,k); count++; from=rpm; cur=v; } Console.WriteLine("{0}: {1} values",name,count); return count; }
 static float OilP(float r){ return r<400?0:Math.Max(1.2f,1.4f+3.8f*(1-(float)Math.Exp(-(r-800)/1700))); }            // bar: about 1.6 at idle, 5 from 5500 rpm
 static float OilT(float r){ return 96+10*(float)Math.Pow(r/9000,1.5); }  static float Water(float r){ return 88+6*(float)Math.Pow(r/9000,1.5); }
 static float Volt(float r){ return r<400?12.4f:13.6f+.5f*Math.Min(1,Math.Max(0,(r-800)/2500)); }

 static AnarkBgf.Property Con(string name){ return b.Elements[1].Properties.First(p=>p.Name!=null&&(p.Name==name||p.Name.StartsWith(name+" "))); }
 static void Feed(string channel,N target){ Check(d.SetTarget(d.Nodes[1],Con(channel),d.PathOf(target)),channel); }

 // the order every game file has: strings in element order then the declared events, base nodes in element order, table by id
 static void Tidy(){ var s=new List<string>(); foreach(var e in b.Elements) foreach(var p in e.Properties) if(p.Kind==AnarkBgf.ValueKind.String){ s.Add(b.Strings[(int)p.Value]); p.Value=(uint)s.Count-1; } var names=b.Declared.SelectMany(x=>x.Strings).Distinct().OrderBy(x=>x).ToList(); var m=new Dictionary<int,int>(); foreach(int i in names){ m[i]=s.Count; s.Add(b.Strings[i]); } foreach(var x in b.Declared) x.Strings=x.Strings.Select(i=>m[i]).ToList(); b.Strings=s;
  var old=d.Bsg.Nodes.ToList(); var parent=old.Select(n=>n.Parent<0?null:old[n.Parent]).ToList(); var now=d.Nodes.Where(n=>n.Base!=null).Select(n=>n.Base).ToList(); Check(now.Count==old.Count,"base nodes"); foreach(var n in now){ var p=parent[old.IndexOf(n)]; n.Parent=p==null?-1:now.IndexOf(p); } d.Bsg.Nodes=now; d.Bsg.Table=d.Bsg.Table.OrderBy(x=>x.Id).ToList(); b.UpdateHeader(); }

 // point of the 800x480 screen -> page units (screen 1066.7x640, its middle at 0,-40)
 static float SX(float x){ return (x-400)*4/3; } static float SY(float y){ return 280-y*4/3; } static float Row(int i){ return 20.625f+112.5f*i; }
 // text as the game really draws it (measured on the screenshot of 2026-12-17): height 4/3 of "size", middle of the digits 0.73*size-33 page units under the node
 static void At(N n,string text,float size,float sx,int align,Color c,float x,float y){ Text(n,text,size,sx,align,c,SX(x),SY(y)+0.73f*size-33,0); }
 static void Main(string[] a){ System.Threading.Thread.CurrentThread.CurrentCulture=System.Globalization.CultureInfo.InvariantCulture; if(a.Length<4){ Console.WriteLine("build <CHE_55_FLM09_10.zip> <png folder> <out folder> <texconv.exe> [car]"); return; } if(a.Length>4) Car=a[4].ToUpperInvariant(); var zip=new ForzaZip(a[0]); Func<string,byte[]> part=x=>{ var e=zip.Entries.FirstOrDefault(q=>q.Name.Replace((char)92,(char)47).ToLowerInvariant()=="digitalgauge/dash_che_55_flm09_10."+x); Check(e!=null,"no "+x+" dash in "+a[0]); return zip.Read(e); };
  d=new AnarkDash(AnarkFbf.Read(part("fbf")),AnarkBgf.Read(part("bgf")),AnarkBsg.Read(part("bsg")));
  Color white=Color.White,yellow=Color.FromArgb(252,231,52);      // the picture colours after comp() of draw.py

  foreach(var p in new[]{"TEXT2","TEXT3","TEXT4","Blocking1","Blocking2","Blocking3","Blocking4","Blocking5"}) DropPath("Background.Static_Graphics."+p);
  foreach(var p in new[]{"TEXT.TEXT_WATER_TEMP_DATA","TEXT.LINE","TEXT.TEXT_TACH_MIN","TEXT.TEXT_TACH_MAX","TEXT.LAP_TEXT.TEXT_LAP_LABEL","TEXT.LAP_TEXT.TEXT_PLACE_LABEL","Template_Overlay"}) DropPath(p);

  // needle gauge; the boost bar starts as a copy of the same gauge
  var bar=Clone(Path("METER_TACH"),"METER_BOOST");
  foreach(var p in new[]{"Base","LCD_Mask","Tach_End_Piece2"}) DropPath("METER_TACH.Group."+p);
  foreach(var p in new[]{"Base","Tach_Dial","Tach_End_Piece2"}) DropPath("METER_BOOST.Group."+p);
  var tach=Path("METER_TACH"); Pos(tach,0,-40,-10); var needle=Path("METER_TACH.Group.Tach_Dial"); Rename(needle,"Needle"); Pos(needle,0,0,0); foreach(var ax in "xyz") Put(needle,"pivot."+ax,0);
  Drive(needle,"rotation",new float[]{0,0,-(float)Math.PI/2},new float[]{0,0,-(float)Math.PI*2});   // the picture points right: down at 0 rpm, right again at 9000; clockwise = decreasing, as in every game needle
  Picture(needle.Children[0],"needle",640,80);

  Pos(Path("METER_BOOST"),0,0,-5); var seg=Path("METER_BOOST.Group.LCD_Mask"); Rename(seg,"Segments"); Pos(seg,0,0,-1); Picture(seg.Children[0],"segments",80,160);
  var fill=Path("METER_BOOST.Group.Tach_End_Piece"); Rename(fill,"Fill"); var pr=fill.Element.Properties; foreach(var ax in "xyz") pr[pr.IndexOf(fill.Element.Find("rotation."+ax))].Hash=HF("scale."+ax); foreach(var ax in "xyz") Put(fill,"rotation."+ax,0);
  foreach(var ax in "xyz") Put(fill,"scale."+ax,1); Pos(fill,0,-58.75f,0);                   // bottom of the bar
  Drive(fill,"scale",new float[]{1,0,1},new float[]{1,1,1}); Pos(fill.Children[0],0,58.75f,0); Flat(fill.Children[0],yellow,42,117.5f);
  b.UpdateHeader(); d=new AnarkDash(d.Fbf,d.Bgf,d.Bsg);
  string[] bars={"METER_BOOST","METER_FUEL"}; Clone(Path(bars[0]),bars[1]);
  // oil and water bars: three fills inside the needle gauge, so they follow the rpm like the numbers
  var f0=Path("METER_TACH.Group.Tach_End_Piece"); string[] fn={"FILL_OIL_PRESSURE","FILL_OIL_TEMP","FILL_WATER_TEMP"}; Rename(f0,fn[0]); var pf=f0.Element.Properties; foreach(var ax in "xyz") pf[pf.IndexOf(f0.Element.Find("rotation."+ax))].Hash=HF("scale."+ax); foreach(var ax in "xyz"){ Put(f0,"rotation."+ax,0); Put(f0,"scale."+ax,1); } Drive(f0,"scale",new float[]{1,0,1},new float[]{1,1,1}); Pos(f0.Children[0],0,58.75f,0); Flat(f0.Children[0],yellow,42,117.5f);
  b.UpdateHeader(); d=new AnarkDash(d.Fbf,d.Bgf,d.Bsg); for(int i=1;i<3;i++) Dup(Path("METER_TACH.Group."+fn[0]),fn[i]); var ff=new Func<float,float>[]{r=>OilP(r)/7,r=>(OilT(r)-60)/70,r=>(Water(r)-50)/70}; int[] fr={2,3,0};
  for(int i=0;i<3;i++){ var q=Path("METER_TACH.Group."+fn[i]); Pos(q,i<2?-505:505,185-150*fr[i]-58.75f+40,6); var tr=b.AnimationTracks.Where(t=>t.Element==q.Index).ToList(); Check(tr.Count==3,"fill tracks"); var k=new List<float[]>(); for(int r=0;r<=9000;r+=500) k.Add(new float[]{(float)Math.Round(r*TMax),ff[i](r)}); tr.Single(t=>(t.Hash&0x07FFFFFF)==(HF("scale.y")&0x07FFFFFF)).Keys=Keys(k); Put(q,"scale.y",ff[i](0)); }
  for(int i=0;i<2;i++) Pos(Path(bars[i]),-505,185-150*i,-5);

  // pictures behind and the data box over the needle
  var bgr=Path("Background"); Pos(bgr,0,0,0); var bs=Path("Background.Static_Graphics"); Pos(bs,0,0,0);
  var plate=Kid(bs,"Base"); Pos(plate,0,0,0); Flat(plate,Color.FromArgb(24,24,26),1280,720);
  var pic=Kid(bs,"TEXT1"); Rename(pic,"Screen"); Picture(pic,"background",1280,640); Pos(pic,0,-40,-1);
  for(int i=0;i<3;i++){ var sq=Dup(pic,"Segments_"+i); Picture(sq,"segments",80,160); Pos(sq,i<2?-505:505,185-150*fr[i],-6); }
  var bx=Dup(pic,"DataBox"); Picture(bx,"databox",320,320); Pos(bx,160,-200,-20);   // after the needle, before the numbers

  Pos(Path("TEXT"),0,0,-30); Pos(Path("TEXT.LAP_TEXT"),0,0,0);
  At(Path("TEXT.TEXT_GEAR_DATA"),"4",78,0.72f,1,white,435,290);
  At(Path("TEXT.TEXT_SPEEDO_DATA"),"187",78,0.66f,1,white,521,290);
  At(Path("TEXT.TEXT_TACH_DATA"),"5.400",56,0.66f,0,white,416,379);
  At(Path("TEXT.TEXT_LAP_TIME_DATA"),"00:27,699",50,0.62f,2,yellow,787,Row(1)+38);
  var best=Dup(Path("TEXT.TEXT_LAP_TIME_DATA"),"TEXT_BEST_LAP_DATA"); At(best,"01:27,699",50,0.62f,2,yellow,787,Row(2)+38); uint bestId=best.Element.Id;
  var fu=Dup(ById(bestId),"TEXT_FUEL_DATA"); At(fu,"62,0",60,0.6f,2,yellow,137,Row(1)+38); uint fuId=fu.Element.Id;
  var bo=Dup(ById(fuId),"TEXT_BOOST_DATA"); At(bo,"1,16",60,0.6f,2,yellow,137,Row(0)+38); uint boId=bo.Element.Id;
  // position as n/m; laps only the current one: without a lap count the game leaves the total empty and the page showed "1/"
  float py=Row(3)+38; At(Path("TEXT.LAP_TEXT.TEXT_PLACE_MIN"),"3",52,0.62f,2,yellow,671,py); At(Path("TEXT.LAP_TEXT.TEXT_PLACE_MAX"),"8",52,0.62f,0,yellow,681,py); var sl=Path("TEXT.LAP_TEXT.TEXT_PLACE_SLASH"); Picture(sl,"slash",40,40); Pos(sl,SX(676),SY(py),0);
  At(Path("TEXT.LAP_TEXT.TEXT_LAP_MIN"),"2",52,0.62f,1,yellow,758,py); At(Path("TEXT.LAP_TEXT.TEXT_LAP_MAX"),"5",10,0.5f,0,yellow,3000,py); var s2=Path("TEXT.LAP_TEXT.TEXT_LAP_SLASH"); Picture(s2,"slash",1,1); Pos(s2,3000,0,0);

  string[] li={"ABS","TCS","STM"}; float[] lx={364,309,385},ly={308,272,272}; for(int i=0;i<3;i++){ var c=Path("METER_"+li[i]); Pos(c,SX(lx[i]),SY(ly[i]),-5); Picture(c.Children.First(x=>x.Record!=null).Children[0],li[i].ToLowerInvariant(),80,40); }

  // 15 shift lights in a row over the screen, lit one after the other over the PROGRESS slide (2000), all together in FLASH
  string sg="METER_SHIFT_LIGHTS.Group."; Pos(Path("METER_SHIFT_LIGHTS"),0,320,-10); var extra=new[]{new[]{"GREEN_4","GREEN_5"},new[]{"YELLOW_2","YELLOW_3"},new[]{"YELLOW_3","YELLOW_4"},new[]{"YELLOW_4","YELLOW_5"},new[]{"RED_2","RED_3"},new[]{"RED_3","RED_4"},new[]{"RED_4","RED_5"}};
  foreach(var x in extra){ var q=Dup(Path(sg+x[0]),x[1]); foreach(var c in q.Children){ if(c.Name.StartsWith("TEXTURE_O")) { string z=c.Name.StartsWith("TEXTURE_ON")?"TEXTURE_ON":"TEXTURE_OFF"; Rename(c,z); var m=AnarkDash.MaterialOf(c); Rename(m,"Material41"); } } }
  string[] col={"GREEN","YELLOW","RED"},tx={"green","amber","red"}; for(int k=0;k<15;k++){ var g=Path(sg+col[k/5]+"_"+(k%5+1)); Put(g,"scale.x",1); Put(g,"scale.y",1); Pos(g,(k-7)*70,0,0); var on=Kid(g,"TEXTURE_ON"); var off=Kid(g,"TEXTURE_OFF"); Picture(on,"light_"+tx[k/5]+"_on",80,80); Picture(off,"light_"+tx[k/5]+"_off",80,80); Put(off,"opacity",100);
   foreach(var s in b.SlidesOf(Path("METER_SHIFT_LIGHTS").Index).Skip(1)){ foreach(var it in s.Entries.First(e=>e.Index==off.Index).Items) if(it[0]==HF("opacity")) it[1]=Bits(100); }
   var tr=b.AnimationTracks.Where(t=>t.Element==on.Index&&t.KeyCount==2).ToList(); Check(tr.Count==1,"light track"); uint end=(uint)Math.Round(2000*(k+1)/15.0); tr[0].Keys[0]=end-10; tr[0].Keys[6]=end; }

  // SHIFT strip: lives in the lights gauge, lit only in FLASH = over 0.9 x the car's own redline (default.xex 82369A88, 826373C8), so it follows car and camshaft
  var sh=Dup(Path(sg+"GREEN_1"),"SHIFT_SIGN"); Drop(sh.Children.First(c=>c.Name.StartsWith("TEXTURE_OFF"))); sh=Path(sg+"SHIFT_SIGN"); Pos(sh,0,-640,-50); var so=sh.Children.Single(); Rename(so,"TEXTURE_ON"); Picture(so,"shift",1280,80); var sht=b.AnimationTracks.Where(t=>t.Element==so.Index).ToList(); Check(sht.Count==2,"strip tracks"); var s0=sht.Single(t=>t.KeyCount==2); s0.Keys[1]=s0.Keys[3]=s0.Keys[5]=s0.Keys[7]=Bits(0);

  int made=Number("OIL_P",boId,OilP,.2f,"0.0",60,.6f,2,yellow,125,Row(2)+38)+Number("OIL_T",boId,OilT,1,"0",60,.6f,2,yellow,125,Row(3)+38)+Number("WATER_T",boId,Water,1,"0",60,.6f,2,yellow,725,Row(0)+38)+Number("VOLT",boId,Volt,.1f,"0.0 V",22,.7f,1,yellow,349,247); Console.WriteLine("values from rpm: "+made);

  Feed("TEXT_BEST_LAP_TIME",ById(bestId)); Feed("TEXT_FUEL",ById(fuId)); Feed("TEXT_BOOST",ById(boId));
  Feed("CONTROL_PROGRESS_BAR_BOOST",Path(bars[0])); Feed("CONTROL_PROGRESS_BAR_FUEL",Path(bars[1]));
  Con("LONG_MAX_TACH").Value=9000; Con("LIST_SPEED_UNIT").Value=1; Con("FLOAT_MAX_FUEL").Float=100; Con("FLOAT_MIN_BOOST").Float=0; Con("FLOAT_MAX_BOOST").Float=2; Con("LIST_BOOST_UNIT").Value=0;

  d.Update(); Tidy(); Directory.CreateDirectory(a[2]); string o=a[2]+"/dash_"+Car.ToLowerInvariant(); File.WriteAllBytes(o+".fbf",d.Fbf.Write()); File.WriteAllBytes(o+".bgf",b.Write()); File.WriteAllBytes(o+".bsg",d.Bsg.Write());
  foreach(var f in Directory.GetFiles(a[1],"srz98_*.png")){ Size s; using(var im=Image.FromFile(f)) s=im.Size; var t=XdsTexture.Create(s.Width,s.Height,DxtFormat.Dxt5,true,1); t.ImportImage(f,a[3]); File.WriteAllBytes(a[2]+"/"+System.IO.Path.GetFileNameWithoutExtension(f)+".xds",t.ToBytes()); }
  Console.WriteLine("elements {0} tracks {1} slides {2}",b.Elements.Count,b.AnimationTracks.Count,b.Slides.Count); }
}
