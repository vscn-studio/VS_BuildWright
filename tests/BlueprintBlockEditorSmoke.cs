using Buildwright.Core;
using Buildwright.Client;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.GameContent;
using System.Numerics;

internal static class BlueprintBlockEditorSmoke
{
    public static void Run(string root)
    {
        var source = new BlueprintDocument
        {
            Metadata = new() { Dimensions = new(2, 1, 1), AnchorOffset = new(1, 0, 0) },
            Schematic = JObject.Parse("""
                { "SizeX":2, "SizeY":1, "SizeZ":1, "BlockCodes":{"1":"game:chisel","3":"game:water","4":"game:decor"},
                  "Indices":[0,0,1], "BlockIds":[1,3,1], "DecorIndices":[0,1], "DecorIds":[4,4],
                  "BlockEntities":{"0":"a","1":"b"}, "ModData":{"0":{"v":"00"},"1":{"v":"01"}},
                  "OriginalPos":{"X":8,"Y":25,"Z":13}, "Entities":["example"] }
                """),
            BlockEntities = [new() { Position = new(0, 0, 0), TreeAscii85 = "a" }, new() { Position = new(1, 0, 0), TreeAscii85 = "b" }],
            ChiselData = [new() { Position = new(0, 0, 0), BlockIds = [1] }, new() { Position = new(1, 0, 0), BlockIds = [1] }]
        };
        var session = new BlueprintBlockEditSession(source, code => code == "game:water",
            (bytes, shift) => bytes + $"@{shift.X},{shift.Y},{shift.Z}");
        var before = session.BuildDocument();
        Check(!session.IsDirty && !session.CanUndo && !session.CanRedo, "Opening dirtied the editor.");
        Check(!session.Add(default, "game:wood") && !session.Replace(default, 1, "game:water") && !session.CanUndo,
            "An occupied layer accepted an edit.");
        Check(session.Remove(default, 3), "Could not remove just the fluid.");
        var dry = session.BuildDocument();
        Check(dry.BlockEntities.Count == 2 && dry.ChiselData.Count == 2 && dry.Schematic["DecorIds"]!.Count() == 2,
            "Removing fluid lost the solid's attachments.");
        session.Undo();
        Check(session.Replace(default, 1, "game:wood") && !session.CanRedo, "Replacement failed to branch after undo.");
        var replaced = session.BuildDocument();
        Check(replaced.Schematic["BlockIds"]!.Values<int>().SequenceEqual([2, 3, 1])
            && replaced.BlockEntities.Single().Position.X == 1 && replaced.ChiselData.Single().Position.X == 1
            && replaced.Schematic["DecorIndices"]!.Values<int>().SequenceEqual([1])
            && replaced.Schematic["BlockEntities"]!["0"] == null && replaced.Schematic["ModData"]!["0"] == null,
            "Single replacement did not isolate the selected block and dependent data.");
        session.MarkSaved();
        session.Undo();
        Check(session.IsDirty && JToken.DeepEquals(before.Schematic, session.BuildDocument().Schematic),
            "Undo did not restore exact ordering, palette and attachments.");
        session.Redo();
        Check(!session.IsDirty && JToken.DeepEquals(replaced.Schematic, session.BuildDocument().Schematic), "Redo lost the save point.");
        session.Undo();
        Check(session.Add(new(-1, 0, 0), "game:brick"), "Could not build outward from the west face.");
        var grown = session.BuildDocument();
        Check(session.IsDirty && !session.CanRedo && grown.Metadata.Dimensions.X == 3 && grown.Metadata.AnchorOffset.X == 2
            && grown.Schematic["Indices"]!.Values<uint>().SequenceEqual([1u, 1u, 2u, 0u])
            && grown.Schematic["DecorIndices"]!.Values<uint>().SequenceEqual([1u, 2u])
            && grown.Schematic["ModData"]!["2"] != null && grown.Schematic["BlockEntities"]!["2"]!.Value<string>() == "b"
            && grown.ChiselData[0].Position.X == 1 && grown.BlockEntities[1].Position.X == 2
            && grown.Schematic["OriginalPos"]!["X"]!.Value<int>() == 7
            && grown.Schematic["Entities"]![0]!.Value<string>() == "example@1,0,0",
            "Growing a negative face misplaced existing content or reused an abandoned save point.");
        var file = Path.Combine(root, "blockedit.vsbp");
        var codec = new BlueprintCodec();
        codec.Write(file, source);
        codec.Write(file, grown, true);
        var reloaded = codec.Read(file);
        Check(JToken.DeepEquals(reloaded.Schematic, grown.Schematic) && reloaded.Metadata.AnchorOffset.X == 2
            && reloaded.Metadata.BlockCount == 4 && reloaded.Metadata.MaterialCount == 4
            && reloaded.Metadata.SchematicSha256 != source.Metadata.SchematicSha256 && File.Exists(file + ".bak"),
            "Saved editor data, counts, checksum or backup did not round-trip.");
        session.Undo();
        Check(source.Metadata.AnchorOffset.X == 1 && JToken.DeepEquals(source.Schematic, session.BuildDocument().Schematic),
            "Undoing growth changed the source document.");
        var wrapper = new JObject { ["schematic"] = source.Schematic.DeepClone(), ["anchorFace"] = "west", ["extra"] = 42 };
        var json = Path.Combine(root, "wrapped.json");
        File.WriteAllText(json, wrapper.ToString());
        var native = new BlueprintBlockEditSession(codec.Read(json), code => code == "game:water");
        Check(native.Remove(default, 1), "Wrapped native blueprint could not be edited.");
        codec.Write(json, native.BuildDocument(), true);
        Check(JObject.Parse(File.ReadAllText(json))["extra"]!.Value<int>() == 42 && codec.Read(json).Metadata.AnchorFace == "west"
            && JToken.DeepEquals(JObject.Parse(File.ReadAllText(json + ".bak")), wrapper), "Native JSON wrapper or backup was lost.");
        var empty = new BlueprintBlockEditSession(new() { Metadata = new() { Dimensions = new(1024, 1, 1) } }, _ => false);
        Check(!empty.Add(new(1024, 0, 0), "game:brick") && !empty.CanUndo, "Coordinate overflow wrapped the schematic.");
        Check(empty.Add(default, "game:brick") && empty.Remove(default, 1), "Could not build and remove the first block.");
        codec.Write(json, empty.BuildDocument(), true);
        var blank = codec.Read(json);
        Check(blank.Metadata.BlockCount == 0 && blank.Metadata.MaterialCount == 0, "Empty blueprint retained material requirements.");
        var bare = new BlueprintBlockEditSession(new() { Metadata = new() { Dimensions = new(2, 1, 1) } }, _ => false);
        bare.Add(new(-1, 0, 0), "game:stone");
        codec.Write(json, bare.BuildDocument(), true);
        var nativeReload = codec.Read(json);
        Check(nativeReload.Metadata.AnchorOffset.X == 1 && nativeReload.Schematic["SizeX"]!.Value<int>() == 3
            && nativeReload.Schematic["schematic"] == null, "Growing bare native JSON lost its anchor or changed its format.");
        foreach (var side in new BlueprintCell[] { new(-1,0,0), new(1,0,0), new(0,-1,0), new(0,1,0), new(0,0,-1), new(0,0,1) })
        {
            var small = new BlueprintBlockEditSession(new() { Metadata = new() { Dimensions = new(1, 1, 1) } }, code => code == "water");
            Check(small.Add(default, "water") && small.Add(default, "solid") && small.Add(side, "solid"), "Face or layer placement failed.");
            var pair = small.BuildDocument();
            static uint Pack(int x, int y, int z) => (uint)(x | (z << 10) | (y << 20));
            uint original = Pack(Math.Max(-side.X, 0), Math.Max(-side.Y, 0), Math.Max(-side.Z, 0));
            uint adjacent = Pack(Math.Max(side.X, 0), Math.Max(side.Y, 0), Math.Max(side.Z, 0));
            Check(pair.Schematic["Indices"]!.Values<uint>().SequenceEqual([original, original, adjacent])
                && pair.Schematic["BlockIds"]!.Values<int>().SequenceEqual([2, 1, 2]), "Growth broke placement coordinates or layer order.");
            small.Undo();
            Check(small.Dimensions == new BlueprintCell(1, 1, 1), "Undo did not restore the previous extents.");
        }
        GroupsAndHistory(source,root);
        ChiselsAndItems(root);
        Console.WriteLine("Blueprint editor passed grouped moves, clipboard, visibility, reset, voxel brushes, native item/chisel round-trips and undo.");
    }

    private static void GroupsAndHistory(BlueprintDocument doc, string root)
    {
        var session = new BlueprintBlockEditSession(doc, c => c == "game:water",(e,_) => e);
        BlueprintCell a = default, b = new(1,0,0);
        var parent = session.GroupCells([a],"Frame",null);
        var child = session.GroupCells([b],"Panels",parent);
        session.UpdateGroup(session.Groups[parent] with { Hidden = true });
        Check(session.Members(parent).ToHashSet().SetEquals([a,b]) && session.Ancestors(child).Any(g => g.Hidden),"Group ancestry or inherited visibility.");
        var clipboard = session.CopyCells([a,b])!;
        int revision = session.Revision;
        Check(!session.Paste(clipboard,a,out _) && session.Revision == revision,"Conflicting paste changed history or groups.");
        Check(session.Paste(clipboard,new(-2,0,0),out var copies) && copies.Length==2 && session.Groups.Count==4,
            "Copy did not preserve the nested branch on the negative face.");
        session.Undo();
        Check(session.Groups.Count==2 && session.Dimensions.X==2,"Paste did not undo in one step.");
        session.Redo();
        var stored = session.BuildDocument();
        Check(stored.Schematic["Indices"]!.Count()==6 && stored.Schematic["DecorIds"]!.Count()==4 &&
            stored.BlockEntities.Count==4 && stored.ChiselData.Count==4,"Attachments or a fluid layer were lost in a group copy.");
        var path = Path.Combine(root,"groups.vsbp");
        var codec = new BlueprintCodec();
        codec.Write(path,stored);
        var reload = new BlueprintBlockEditSession(codec.Read(path),_=>false);
        Check(reload.Groups[child].Parent==parent && reload.Groups[parent].Hidden &&
            reload.Members(parent).ToHashSet().SetEquals([new(2,0,0),new(3,0,0)]),"Group coordinates or hidden state did not reload.");
        session.MarkSaved();
        Check(session.TransformCells([a,b],p=>p+new BlueprintCell(1,1,0),null,out var moved) && moved.Length==2,"Atomic move failed.");
        session.RemoveGroup(parent,true);
        Check(!session.Members(parent).Any() && session.Groups.Count==2,"Deleting the parent did not delete its subtree.");
        session.Undo();
        Check(session.Members(parent).ToHashSet().SetEquals(moved),"Undo subtree deletion failed.");
        Check(session.ResetToSaved() && !session.IsDirty && JToken.DeepEquals(stored.Schematic,session.BuildDocument().Schematic),"Revert omitted groups or bounds.");
        session.Undo();
        Check(session.IsDirty && session.Tile(moved[0]) != null,"Revert could not be undone.");
        BlueprintEditor.Crop(stored,new(2,0,0),new(4,1,1));
        var cropped = new BlueprintBlockEditSession(stored,_=>false);
        Check(cropped.Members(parent).ToHashSet().SetEquals([a,b]) && stored.Schematic["ModData"]!.Count()==2,
            "Library crop did not translate group membership and mod data.");
    }

    private static void ChiselsAndItems(string root)
    {
        var stone = new Block { BlockId=17,Code=new("game:stone") };
        var micro = new BlockChisel { BlockId=18,Code=new("game:chiseledblock"),EntityClass="Chisel" };
        var ground = new BlockGroundStorage { BlockId=19,Code=new("game:groundstorage"),EntityClass="GroundStorage" };
        var item = new Item { ItemId=21,Code=new("game:test-item") };
        var blocks = new[] { stone,micro,ground }.ToDictionary(b=>b.Code.ToString());
        var world = SpecialBlockMeshSmoke.Proxy<IClientWorldAccessor>((m,args) => m.Name switch
        {
            "GetBlock" when args[0] is AssetLocation code => blocks.GetValueOrDefault(code.ToString()),
            "GetItem" => item,
            _ => null
        });
        var api = SpecialBlockMeshSmoke.Proxy<ICoreClientAPI>((m,_)=>m.Name=="get_World" ? world : null);
        var s = new BlueprintBlockEditSession(new() { Metadata=new() { Dimensions = new(1,1,1) },
            Schematic=JObject.Parse("""{"BlockCodes":{"7":"game:stone"},"ItemCodes":{"21":"another:old"},"Indices":[0],"BlockIds":[7]}""") },_=>false);
        var editing = new BlueprintEditorTools(api,s);
        var before = s.BuildDocument().Schematic;
        var selectedStack = new ItemStack(item,12);
        selectedStack.Attributes.SetString("finish","painted");
        Check(editing.PlaceStack(default,selectedStack,7,1,0),"Could not place a registered item in ground storage.");
        var stored = s.BuildDocument();
        var payload = BlockEntityCapture.Decode(stored.Schematic["BlockEntities"]!["0"]!.Value<string>()!)!;
        var stack = payload.GetTreeAttribute("inventory")!.GetTreeAttribute("slots")!.GetItemstack("0")!;
        Check(stack.StackSize==1 && stack.Attributes.GetString("finish")=="painted" && selectedStack.StackSize==12 &&
            stack.Id!=21 && stored.Schematic["ItemCodes"]![stack.Id.ToString()]!.Value<string>()=="game:test-item" &&
            Math.Abs(payload.GetFloat("meshAngle")-Math.PI/2)<.001 && payload.GetBool("forceStorageProps"),"Portable item ID or orientation lost.");
        s.Undo();
        Check(JToken.DeepEquals(before,s.BuildDocument().Schematic),"Undo item placement leaked palette entries.");
        var hit = new BlueprintSurface(default,7,new(0,1,0),new Vector3(.52f,1,.52f));
        Check(editing.Sculpt(hit,SculptAction.Carve,2,"game:stone",null),"Could not carve a regular block.");
        var document = s.BuildDocument();
        var data = document.ChiselData.Single();
        Check(Volume(data)==4096-8 && data.OriginalVoxelCuboids.Single()==BlueprintSculpt.FullCube,"Incorrect carved solid or original extents.");
        var path = Path.Combine(root,"sculpt.json");
        new BlueprintCodec().Write(path,document);
        var reloaded = new BlueprintBlockEditSession(new BlueprintCodec().Read(path),_=>false);
        var native = BlueprintItemModelExport.ReadChisel(reloaded.Tile(default)!.Payload!,new())!;
        Check(ChiselVoxelComparer.HasSameVoxelMaterials(data,native),"Native JSON lost the voxel payload.");
        var next = new BlueprintEditorTools(api,reloaded);
        int chiselId = reloaded.Tile(default)!.Blocks.Single().Id;
        Check(next.Sculpt(hit with { BlockId=chiselId, Point=new(.52f,.875f,.52f) },SculptAction.Build,2,"game:stone",null) &&
            Volume(reloaded.BuildDocument().ChiselData.Single())==4096,"Cannot continue sculpting a native-only blueprint.");
        var full = new ChiselVoxelData { BlockIds=[7],VoxelCuboids=[BlueprintSculpt.FullCube] };
        var island = BlueprintSculpt.Brush(full,new(1,15,1),new(0,1,0),1,7,SculptAction.Island)!;
        Check(Volume(island)==3840,"Planer island crossed the picked face plane.");
        var extruded = BlueprintSculpt.Brush(island,new(1,14,1),new(0,1,0),1,7,SculptAction.MatchPlane,true)!;
        Check(Volume(extruded)==4096,"Planer could not extend a matching face.");
        Check(Volume(BlueprintSculpt.Brush(full,new(0,15,0),new(0,1,0),1,7,SculptAction.Push)!)==3840,"Wedge push exceeded the block.");
        s.Undo();
        Check(JToken.DeepEquals(before,s.BuildDocument().Schematic),"Undo carve left a changed entity, palette or material.");
        static int Volume(ChiselVoxelData data) => data.VoxelCuboids.Sum(v =>
            ((int)(v>>12&15)-(int)(v&15)+1)*((int)(v>>16&15)-(int)(v>>4&15)+1)*((int)(v>>20&15)-(int)(v>>8&15)+1));
    }

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }
}
