using System.Reflection;
using Buildwright.Client;
using Buildwright.Core;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.Client.NoObf;
using Vintagestory.GameContent;

internal static class SpecialBlockMeshSmoke
{
    private static readonly Type Capture = typeof(BlueprintCodec).Assembly.GetType("Buildwright.Client.BlockEntityCapture")!;

    public static void Run()
    {
        StoredMaterials();
        ChiseledChest();
        Furrows();
        Roofing();
        var install = Environment.GetEnvironmentVariable("VINTAGE_STORY");
        if (string.IsNullOrEmpty(install))
        {
            Console.WriteLine("Special-block asset checks skipped: set VINTAGE_STORY to the game installation.");
            return;
        }
        MaterialNames(install);
        var harness = new Harness(Path.Combine(install, "assets", "survival"));
        Containers(harness);
        Doors(harness);
        Trapdoors(harness);
        Console.WriteLine("Special-block meshes passed: roofing interfaces, container types/angles, doors, 16 trapdoor shapes and 24 mount orientations.");
    }

    private static void MaterialNames(string install)
    {
        const string locale = "zh-cn";
        var original = Lang.CurrentLocale;
        var originalDefault = Lang.DefaultLocale;
        var previous = Lang.AvailableLanguages.GetValueOrDefault(locale);
        var service = new TranslationService(locale, Proxy<ILogger>((_, _) => null), null!, EnumLinebreakBehavior.AfterWord);
        var temp = Directory.CreateTempSubdirectory("buildwright-lang-");
        try
        {
            // Both API versions preload language files from game/lang.
            var directory = temp.CreateSubdirectory("game/lang");
            var file = Path.Combine(directory.FullName, locale + ".json");
            File.Copy(Path.Combine(AppContext.BaseDirectory, "assets", "buildwright", "lang", locale + ".json"), file);
            File.Copy(Path.Combine(install, "assets", "game", "lang", locale + ".json"),
                Path.Combine(directory.CreateSubdirectory("vanilla").FullName, locale + ".json"));
            service.PreLoad(temp.FullName);
            Lang.AvailableLanguages[locale] = service;
            Lang.DefaultLocale = locale;
            Lang.ChangeLanguage(locale);
            PlacedMaterialNames();
            PlacementHints();
            var path = Environment.GetEnvironmentVariable("BUILDWRIGHT_VSROOFING_ASSEMBLY");
            var roofType = File.Exists(path) ? Assembly.LoadFrom(path).GetType("VSRoofing.RoofBlock")! : typeof(Block);
            foreach (var (side, direction) in new[] { ("east", "东"), ("south", "南"), ("west", "西"), ("north", "北") })
            foreach (var (type, label) in new[] { ("filled", "填充屋顶"), ("bare", "屋顶框架") })
            {
                var block = (Block)Activator.CreateInstance(roofType)!;
                block.BlockId = 34587;
                block.Code = new AssetLocation($"vsroofing:roof-{type}-{side}");
                var stack = new ItemStack(block);
                var name = BuildwrightLang.MaterialName(stack, block.Code.ToString());
                Check(name == $"{label}（朝{direction}）" && stack.Id == 34587, $"Roof checklist name: {name}");
            }
            File.WriteAllText(file, new JObject { ["vsroofing:block-roof-filled-east"] = "已有译名" }.ToString());
            service.PreLoad(temp.FullName);
            var translated = new ItemStack(new Block { Code = new AssetLocation("vsroofing:roof-filled-east") });
            Check(BuildwrightLang.MaterialName(translated, "") == "已有译名", "Prefer the active language pack");
            Console.WriteLine("VS Roofing material names passed for all eight variants and existing translations.");
        }
        finally
        {
            Lang.ChangeLanguage(original);
            Lang.DefaultLocale = originalDefault;
            if (previous == null) Lang.AvailableLanguages.Remove(locale);
            else Lang.AvailableLanguages[locale] = previous;
            temp.Delete(true);
        }
    }

    private static void PlacedMaterialNames()
    {
        var pine = new ItemStack(new Block { Code = new("game:log-grown-pine-ud") });
        Check(BuildwrightLang.MaterialName(pine, "") == "松树原木", "Use the placed pine log name");
        var tree = new TreeAttribute();
        tree.SetString("material", "iron");
        tree.SetString("glass", "quartz");
        var schematic = new BlockSchematic
        {
            BlockCodes = { [12] = new("game:lantern-large-down") },
            Indices = { 1 }, BlockIds = { 12 },
            BlockEntities = { [1] = BlockEntityCapture.EncodeTree(tree) }
        };
        var lantern = new ItemStack(new BlockLantern { BlockId = 3359, Code = new("game:lantern-large-down") });
        BlockEntityCapture.ApplyLanternAttributes(lantern, schematic);
        Check(BuildwrightLang.MaterialName(lantern, "") == "大型铁提灯" && lantern.Attributes.GetString("glass") == "quartz",
            "Use the lantern's saved metal and glass");
        var rotated = new ItemStack(new BlockLantern { Code = new("game:lantern-large-west") });
        BlockEntityCapture.ApplyLanternAttributes(rotated, schematic, _ => "game:lantern-large-west");
        Check(BuildwrightLang.MaterialName(rotated, "") == "大型铁提灯", "Keep lantern metal after rotation");
        var fence = new ItemStack(new BlockFence { BlockId = 11737, Code = new("game:woodenfence-oak-empty-free") });
        Check(BuildwrightLang.MaterialName(fence, "") == "橡木栅栏" && fence.Id == 11737, "Fence inventory name");
        var dll = Environment.GetEnvironmentVariable("BUILDWRIGHT_OILLAMPS_ASSEMBLY");
        var lampType = File.Exists(dll) ? Assembly.LoadFrom(dll).GetType("OilLampCeilingFix.BlockCeilingLamp")! : typeof(BlockOilLamp);
        foreach (var path in new[] { "ceilingfix-earthyorange-down-east-normal", "ceilingfix-earthyorange-down-west-raised",
                     "wallfix-earthyorange-down-north-2" })
        {
            var block = (Block)Activator.CreateInstance(lampType)!;
            block.Code = new("game:oillamp" + path);
            block.BlockId = 43518;
            var lamp = new ItemStack(block);
            var name = BuildwrightLang.MaterialName(lamp, "");
            Check(name == "土橙色陶瓷油灯" && lamp.Id == 43518, $"Oil lamp inventory name: {name}");
        }
        Console.WriteLine("Lantern, fence and oil lamp names passed using the game's Chinese translations.");
    }

    private static void PlacementHints()
    {
        var pine = new Block { BlockId = 1, Code = new("game:log-grown-pine-ud") };
        var stone = new Block { BlockId = 2, Code = new("game:rock-granite") };
        var world = Proxy<IWorldAccessor>((method, args) => method.Name switch
        {
            "GetBlock" => (int)args[0]! == 1 ? pine : stone,
            _ => throw new NotSupportedException(method.Name)
        });
        static string Text(BuildwrightControlHudSnapshot hint) =>
            string.Join(" ", hint.Lines.SelectMany(line => line.Segments).Select(part => part.Text));
        Check(Text(PlacementGuide.BlockHint(pine, null, null, false)).Contains("松树原木") &&
            Text(PlacementGuide.BlockHint(pine, null, new ItemStack(pine), false)).Contains("已手持") &&
            Text(PlacementGuide.BlockHint(pine, null, null, true)).Contains("自动"), "Placement item and mode hints");
        var stack = new ItemStack(new Block { BlockId = 3, Code = new("game:chiseledblock") });
        MaterialIcon.ApplyChiselPreview(stack, new ChiselVoxelData
        {
            BlockIds = [1, 2], VoxelCuboids = [0x00ff7000, 0x01fff008]
        });
        var carving = BlueprintItemModelExport.ReadChiselAttributes(stack.Attributes, new Int3())!;
        var shape = ChiselPortfolio.Create(carving, id => world.GetBlock(id).Code.ToString())!;
        var vanilla = Text(PlacementGuide.CarvingHint(world, carving, shape, true, false, null, null, null, null));
        Check(vanilla.Contains("松树原木") && vanilla.Contains("凿子") && !vanilla.Contains(".pf"), "Vanilla carving tools");
        var panto = new ItemStack(new Item(5) { Code = new("chiseltools:pantograph-steel") });
        Check(PantographCarving.IsPantograph(panto) &&
            !PantographCarving.IsPantograph(new ItemStack(new Item(6) { Code = new("chiseltools:doortool-steel") })),
            "Only pantographs offer direct carving");
        var direct = Text(PlacementGuide.CarvingHint(world, carving, shape, false, false, panto, null, "K", "P", "屋檐", "F8"));
        Check(direct.Contains("F8") && direct.Contains("一键雕刻") && !direct.Contains("凿子") &&
            !direct.Contains(".pf"), "Show the bound key instead of instructions for a different tool");
        var first = Text(PlacementGuide.CarvingHint(world, carving, shape, true, false, null, null, "K", "P", null, "F8"));
        Check(first.Contains("松树原木") && first.Contains("弓形架") && first.Contains("F8") && first.Contains("命名"),
            "Explain direct carving alongside named portfolio export before the base is placed");
        if (Environment.GetEnvironmentVariable("BUILDWRIGHT_CHISELTOOLS_ASSEMBLY") is { Length: > 0 } dll)
            PantographSmoke.Run(Assembly.LoadFrom(dll), pine, stone, carving, shape);
        string Hint(string? saved = "屋檐") => Text(PlacementGuide.CarvingHint(world, carving, shape, false, true, panto, null, "K", "P", saved));
        Check(Hint(null).Contains("命名") && !Hint(null).Contains(".pf"), "Prompt for a name before loading");
        Check(Hint().Contains(".pf load 屋檐"), "Load the shape by its given name");
        Check(Hint("屋檐 东").Contains("屋檐 东") && !Hint("屋檐 东").Contains(".pf"), "Use the browser for multi-word names");
        panto.Attributes.SetBytes("copiedblockvoxels", shape.Voxels);
        Check(Hint().Contains(".pf load "), "A matching shape alone does not match the palette");
        panto.Attributes.SetBytes("copiedmateriallist", shape.Materials);
        Check(Hint().Contains("粘贴形状和材料") && !Hint().Contains(".pf"), "Loaded pantograph paste mode");
        panto.Attributes.SetBool("materialpasteok", false);
        Check(Hint().Contains("仅粘贴形状"), "Respect ChiselTools material paste restrictions");
    }

    private static void StoredMaterials()
    {
        var schematic = new BlockSchematic
        {
            ItemCodes = { [12] = new("game:hoe-iron") },
            BlockCodes = { [12] = new("game:wateringcan-tan-fired") }
        };
        var tree = new TreeAttribute();
        var slots = tree.GetOrAddTreeAttribute("inventory").GetOrAddTreeAttribute("slots");
        slots.SetItemstack("1", new ItemStack(new Item(12), 3));
        slots.SetItemstack("2", new ItemStack(new Block { BlockId = 12 }));
        schematic.BlockEntities[0] = BlockEntityCapture.EncodeTree(tree);
        var stacks = BlockEntityCapture.GroundMaterials(schematic, 0)
            .Append(("game:groundstorage", 1)).Append(("game:hoe-iron", 1));
        var rows = MaterialCounter.CountStacks(stacks, MatchingMode.Strict);
        Check(rows.Count == 2 && rows.Single(r => r.Code == "game:hoe-iron").Required == 4 &&
            rows.Single(r => r.Code == "game:wateringcan-tan-fired").Required == 1,
            "Ground storage must count real stacks using separate block and item palettes");
    }

    private static void ChiseledChest()
    {
        var tree = new TreeAttribute();
        tree.SetFloat("meshAngle", GameMath.PIHALF);
        var stack = new ItemStack(new Block { BlockId = 648 });
        stack.Attributes["materials"] = new IntArrayAttribute(new int[] { 12832, 8130 });
        uint[] cuboids = [0x00ff7000, 0x01ff8008];
        stack.Attributes["cuboids"] = new IntArrayAttribute(cuboids);
        tree.SetItemstack("itemstack", stack);
        var payload = BlockEntityCapture.EncodeTree(tree);
        var decoded = BlockEntityCapture.Decode(payload);
        var cover = BlockEntityCapture.ReadChestCover(new("chiseltools:chiseledchest-east"), decoded);
        Check(cover != null && cover.VoxelCuboids.SequenceEqual(cuboids) &&
            cover.BlockIds.SequenceEqual([12832, 8130]) && cover.OriginalVoxelCuboids.Single() == BlueprintSculpt.FullCube,
            "A QP chest must retain its nested cover without applying the chest rotation");
        Check(BlockEntityCapture.ReadChestCover(new("game:chest-east"), decoded) == null &&
            BlueprintItemModelExport.ReadChisel(payload, new Int3()) == null,
            "Nested covers are neither ordinary chest inventories nor standalone carving targets");
    }

    private static void Furrows()
    {
        var path = Environment.GetEnvironmentVariable("BUILDWRIGHT_PRIMITIVE_SURVIVAL_ASSEMBLY");
        if (string.IsNullOrEmpty(path)) return;
        var root = Path.Combine(Path.GetDirectoryName(path)!, "assets", "primitivesurvival");
        var harness = new Harness(root);
        var block = new Block
        {
            Code = new("primitivesurvival:furrowedland-low-free"), EntityClass = "befurrowedland",
            Shape = new CompositeShape { Base = new("primitivesurvival:shapes/block/pipe/soil/base.json") }
        };
        var type = Assembly.LoadFrom(path).GetType("PrimitiveSurvival.ModSystem.BEFurrowedLand")!;
        var native = Activator.CreateInstance(type);
        var generate = type.GetMethod("GenMesh", [typeof(ICoreClientAPI), typeof(string), typeof(ITexPositionSource), typeof(char)])!;
        for (int mask = 0; mask < 16; mask++)
        {
            string connections = new("nsew".Where((_, i) => (mask & (1 << i)) != 0).ToArray());
            var tree = new TreeAttribute();
            tree.SetString("currentConnections", connections);
            var actual = BlockEntityCapture.TryBuildMesh(harness.Api, new BlockSchematic(), block, BlockEntityCapture.EncodeTree(tree));
            var expected = Tessellate(harness.Load(block.Shape.Base), harness.Textures);
            foreach (char side in "nsew".Except(connections))
            {
                var wall = (MeshData)generate.Invoke(native, [harness.Api, "primitivesurvival:shapes/block/pipe/soil/side", harness.Textures, side])!;
                expected.AddMeshData(wall);
                wall.Dispose();
            }
            Check(actual != null, "Furrow mesh missing");
            SameVertices(actual!, expected, $"Furrow openings must match Primitive Survival for '{connections}'");
            actual!.Dispose();
            expected.Dispose();
        }
        Console.WriteLine("Primitive Survival furrow meshes passed for all 16 horizontal connection masks.");
    }

    private static void Containers(Harness harness)
    {
        var blockJson = JObject.Parse(File.ReadAllText(Path.Combine(harness.AssetsRoot, "blocktypes/wood/chest.json")));
        var block = new BlockGenericTypedContainer
        {
            Code = new AssetLocation("chest-east"),
            Attributes = new JsonObject(blockJson["attributes"]!),
            Shape = new CompositeShape { rotateY = 270 }
        };
        foreach (var type in new[] { "normal-generic", "owl", "golden-aged", "collapsed2" })
        foreach (var degrees in new[] { 0, 90, 180, 270, 22.5f, 112.5f, -67.5f })
        {
            var tree = new TreeAttribute();
            tree.SetString("type", type);
            tree.SetFloat("meshAngle", degrees * GameMath.DEG2RAD);
            harness.Textures.Keys.Clear();
            var actual = Invoke<MeshData>("TryBuildContainerMesh", harness.Api, block, tree);
            var path = block.Attributes["shape"][type].AsString();
            var shape = harness.Load(new AssetLocation("shapes/" + path + ".json"));
            var expected = Tessellate(shape, new Textures()).Rotate(new Vec3f(.5f, .5f, .5f), 0, degrees * GameMath.DEG2RAD, 0);
            SameVertices(actual, expected, $"Container {type} at {degrees} degrees must apply the saved full angle once");
            Check(harness.Textures.Keys.Count > 0 && harness.Textures.Keys.All(key => key.StartsWith(type + "-")),
                $"Container {type} must use its own material prefix");
            actual.Dispose();
            expected.Dispose();
        }
        var defaultMesh = Invoke<MeshData>("TryBuildContainerMesh", harness.Api, block, new TreeAttribute());
        Check(defaultMesh.VerticesCount > 0, "Older container trees without a type must use the block default");
        defaultMesh.Dispose();
    }

    private static void Doors(Harness harness)
    {
        var location = new AssetLocation("shapes/block/wood/door/solid.json");
        var block = new Block
        {
            Code = new AssetLocation("door-solid-walnut"),
            Attributes = new JsonObject(new JObject()),
            Shape = new CompositeShape { Base = location }
        };
        block.BlockBehaviors = [new BlockBehaviorDoor(block)];
        block.CollectibleBehaviors = block.BlockBehaviors;
        var shape = harness.Load(location);
        var before = JObject.FromObject(shape).ToString();
        foreach (bool inverted in new[] { true, false })
        foreach (bool opened in new[] { true, false })
        {
            var tree = new TreeAttribute();
            tree.SetFloat("rotateYRad", GameMath.PIHALF);
            tree.SetBool("invertHandles", inverted);
            tree.SetBool("opened", opened);
            var actual = Invoke<MeshData>("TryBuildDoorMesh", harness.Api, block, tree);
            var expected = Tessellate(shape, new Textures());
            if (opened) expected.Rotate(new Vec3f(1f / 16, 0, 15f / 16), 0, GameMath.PIHALF, 0);
            expected.Rotate(0, inverted ? -GameMath.PIHALF : GameMath.PIHALF, 0);
            if (inverted) expected.MatrixTransform(new Matrixf().Translate(1, 0, 0).Scale(-1, 1, 1).Values);
            SameVertices(actual, expected, $"Door pose failed for opened={opened}, inverted={inverted}");
            actual.Dispose();
            expected.Dispose();
        }
        Check(JObject.FromObject(shape).ToString() == before, "Preview must not change the shared door shape");
    }

    private static void Trapdoors(Harness harness)
    {
        var generic = new ModernRoof();
        typeof(BlockEntity).GetProperty("Block")!.SetValue(generic, new Block { CollisionBoxes = [] });
        var vanilla = new BEBehaviorTrapDoor(generic);
        var vanillaTransform = typeof(BEBehaviorTrapDoor).GetMethod("getTfMatrix", BindingFlags.NonPublic | BindingFlags.Instance)!;
        foreach (var face in BlockFacing.ALLFACES)
        foreach (var degrees in new[] { 0, 90, 180, 270 })
        {
            var tree = new TreeAttribute();
            tree.SetInt("attachedFace", face.Index);
            tree.SetInt("rotDeg", degrees);
            vanilla.AttachedFace = face.Index;
            vanilla.RotDeg = degrees;
            var expected = (Matrixf)vanillaTransform.Invoke(vanilla, [0f])!;
            var actual = Invoke<Matrixf>("TrapdoorTransform", tree);
            Check(actual.Values.Zip(expected.Values).All(pair => Math.Abs(pair.First - pair.Second) < .00001),
                $"Trapdoor mount {face.Code}/{degrees} must match vanilla");
        }

        foreach (var material in new[] { "wood", "metal" })
        foreach (var file in Directory.GetFiles(Path.Combine(harness.AssetsRoot, "shapes/block", material, "trapdoor"), "*.json"))
        {
            var location = new AssetLocation(Path.GetRelativePath(harness.AssetsRoot, file).Replace('\\', '/'));
            var source = harness.Load(location);
            var before = JObject.FromObject(source).ToString();
            var hinge = source.GetElementByName("N frame")!;
            var origin = source.GetElementByName("origin")!;
            var pivot = new Vec3f((float)(origin.From![0] + hinge.RotationOrigin![0]) / 16,
                (float)(origin.From[1] + hinge.RotationOrigin[1]) / 16,
                (float)(origin.From[2] + hinge.RotationOrigin[2]) / 16);
            var block = new Block
            {
                Code = new AssetLocation("trapdoor-" + material),
                Attributes = new JsonObject(new JObject()),
                Shape = new CompositeShape { Base = location }
            };
            block.BlockBehaviors = [new BlockBehaviorTrapDoor(block)];
            block.CollectibleBehaviors = block.BlockBehaviors;
            foreach (var opened in new[] { false, true })
            {
                var tree = new TreeAttribute();
                tree.SetInt("attachedFace", BlockFacing.UP.Index);
                tree.SetBool("opened", opened);
                harness.Textures.Keys.Clear();
                var actual = Invoke<MeshData>("TryBuildTrapdoorMesh", harness.Api, block, tree);
                var expected = Tessellate(source, new Textures());
                if (opened) expected.Rotate(pivot, -GameMath.PIHALF, 0, 0);
                SameVertices(actual, expected, $"{location}/{opened}: trapdoors must open around their hinge");
                Check(ReferenceEquals(harness.LastTextureBlock, block) && harness.Textures.Keys.Count > 0,
                    "Trapdoor textures must come from the selected block rather than a shared style cache");
                actual.Dispose();
                expected.Dispose();
            }
            Check(JObject.FromObject(source).ToString() == before, "Opening a preview must not mutate the shared shape");
        }
    }

    private static void Roofing()
    {
        RoofPreviewInitialization();
        var tesselator = Proxy<ITesselatorAPI>((_, _) => throw new InvalidOperationException("Unexpected tessellator use"));
        var capi = Proxy<ICoreClientAPI>((method, _) => method.Name == "get_Tesselator" ? tesselator : throw new NotSupportedException(method.Name));
        var block = new Block { Code = new AssetLocation("vsroofing:autoroof-north") };
        var partial = Invoke<MeshData>("TryBuildDynamicCompositeMesh", capi, block, new RoofWithoutNeighbors());
        Check(partial.VerticesCount == 4, "A failed fence lookup must preserve the roof");
        partial.Dispose();
        foreach (var entity in new BlockEntity[] { new LegacyRoof(), new ModernRoof() })
        {
            var actual = Invoke<MeshData>("TryBuildDynamicCompositeMesh", capi, block, entity);
            Check(actual.VerticesCount == 12 && actual.IndicesCount == 18,
                "Roof preview must combine roof, fence connection and plant on both API generations");
            actual.Translate(100, 0, 0);
            var again = Invoke<MeshData>("TryBuildDynamicCompositeMesh", capi, block, entity);
            Check(again.xyz.Take(again.VerticesCount * 3).Max() < 10, "Roof preview must own its mesh data");
            actual.Dispose();
            again.Dispose();
        }

        var container = new CachedContainer { MeshAngle = GameMath.PIHALF };
        var cachedVertices = container.Cached.xyz.ToArray();
        var first = Invoke<MeshData>("TryBuildEntityMesh", capi, container);
        var second = Invoke<MeshData>("TryBuildEntityMesh", capi, container);
        SameVertices(first, second, "Repeated previews must not accumulate rotation in a cached entity mesh");
        Check(container.Cached.xyz.SequenceEqual(cachedVertices), "Preview rotation must not mutate the entity mesh cache");
        first.Dispose();
        second.Dispose();
        container.Cached.Dispose();

        // Optional external fixture: inspect the user's mod without shipping its DLL.
        var modPath = Environment.GetEnvironmentVariable("BUILDWRIGHT_VSROOFING_ASSEMBLY");
        if (!string.IsNullOrWhiteSpace(modPath))
        {
            var assembly = Assembly.LoadFrom(modPath);
            RoofMigrationContract(assembly);
            foreach (var name in new[] { "AutoRoofEntity", "AutoRoofEntityChiseled" })
            {
                var dataType = assembly.GetType("VSRoofing." + name)!.GetProperty("RoofData")!.PropertyType;
                Check(dataType.GetProperty("FrameStack")?.SetMethod?.IsPublic == true &&
                    dataType.GetMethod("SetMaterials", [dataType.GetProperty("Materials")!.PropertyType]) != null,
                    $"{name} must support refreshing the variants after ID remapping");
                foreach (var method in new[] { "GenerateRoofMesh", "GenerateFenceConnectMesh", "GeneratePlantMesh" })
                    Check(dataType.GetMethod(method, [typeof(ITesselatorAPI)])?.ReturnType == typeof(MeshData),
                        $"{name}.RoofData.{method} must match the actual VS Roofing assembly");
            }
            Console.WriteLine("VS Roofing assembly contract passed: " + modPath);
        }
    }

    private static void RoofPreviewInitialization()
    {
        foreach (var face in BlockFacing.HORIZONTALS)
        foreach (var ridge in new[] { false, true })
        {
            var block = new Block { Code = new AssetLocation("vsroofing:roof-bare-" + face.Code), EntityClass = "preview-roof" };
            block.VariantStrict["side"] = face.Code;
            var tree = new TreeAttribute();
            tree.SetString("direction", face.Code);
            tree.SetInt("Frame", 2564);
            tree.SetInt("BuildNumber", 0);
            tree.SetInt("Type", ridge ? 2 : 0);
            tree.SetBool("RidgeShapeResolved", false);
            var payload = (string)Capture.GetMethod("EncodeTree")!.Invoke(null, [tree])!;
            var oak = new Item(2599) { Code = new AssetLocation("game:plank-oak") };
            var registry = Proxy<IClassRegistryAPI>((method, _) => method.Name == "CreateBlockEntity"
                ? new MigratingRoof() : throw new NotSupportedException(method.Name));
            var world = Proxy<IClientWorldAccessor>((method, args) => method.Name switch
            {
                "GetItem" when args[0] is AssetLocation code && code == oak.Code => oak,
                "get_ClassRegistry" => registry,
                "get_Side" => EnumAppSide.Client,
                _ => throw new NotSupportedException(method.Name)
            });
            var logger = Proxy<ILogger>((_, _) => null);
            var tesselator = Proxy<ITesselatorAPI>((_, _) => throw new InvalidOperationException("Unexpected tessellator use"));
            var capi = Proxy<ICoreClientAPI>((method, _) => method.Name switch
            {
                "get_World" => world,
                "get_Logger" => logger,
                "get_Tesselator" => tesselator,
                _ => throw new NotSupportedException(method.Name)
            });
            var schematic = new BlockSchematic { ItemCodes = { [2564] = oak.Code } };
            var actual = (MeshData?)Capture.GetMethod("TryBuildMesh")!.Invoke(null,
                [capi, schematic, block, payload, null, null]);
            Check(actual != null, "Roof preview must survive entity initialization");
            var expected = CubeMeshUtil.GetCubeFace(face);
            SameVertices(actual!, expected, $"{face.Code}/{ridge}: initialization must preserve saved roof orientation");
            Check(payload == (string)Capture.GetMethod("EncodeTree")!.Invoke(null, [tree])!,
                "Roof preview must not rewrite the stored blueprint");
            actual!.Dispose();
            expected.Dispose();
        }
        var other = new TreeAttribute();
        other.SetInt("BuildNumber", 7);
        Capture.GetMethod("PrepareRoofPreviewTree", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, [new Block { Code = new AssetLocation("game:stone") }, other]);
        Check(other.GetInt("BuildNumber") == 7 && !other.HasAttribute("RidgeShapeResolved"),
            "Roof migration suppression must not affect other mods");
    }

    private static void RoofMigrationContract(Assembly assembly)
    {
        var dataType = assembly.GetType("VSRoofing.AutoRoofData")!;
        var configField = assembly.GetType("VSRoofing.VSRoofingModSystem")!.GetField("Config")!;
        configField.SetValue(null, Activator.CreateInstance(configField.FieldType));
        var callbacks = 0;
        var events = Proxy<IClientEventAPI>((method, _) => method.Name == "RegisterCallback"
            ? (long)++callbacks : throw new NotSupportedException(method.Name));
        var api = Proxy<ICoreClientAPI>((method, _) => method.Name == "get_Event"
            ? events : throw new NotSupportedException(method.Name));
        foreach (var ridge in new[] { false, true })
        {
            var owner = new ModernRoof { Api = api, Pos = new BlockPos(0, 1, 0) };
            var block = new Block { Code = new AssetLocation("vsroofing:roof-bare-east") };
            block.VariantStrict["side"] = "east";
            owner.Block = block;
            var data = Activator.CreateInstance(dataType)!;
            dataType.GetField("Owner")!.SetValue(data, owner);
            var ridgeRoofInfo = dataType.GetField("RidgeRoofInfo")!;
            ridgeRoofInfo.SetValue(data, Array.CreateInstance(ridgeRoofInfo.FieldType.GetElementType()!, 4));
            var roofType = dataType.GetProperty("RoofType")!;
            roofType.SetValue(data, Enum.ToObject(roofType.PropertyType, ridge ? 2 : 0));
            var build = dataType.GetField("BuildNumber", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var resolved = dataType.GetField("RidgeShapeResolved", BindingFlags.Instance | BindingFlags.NonPublic)!;
            build.SetValue(data, 0);
            resolved.SetValue(data, false);
            var initialize = dataType.GetMethod("Initialize")!;
            var before = callbacks;
            initialize.Invoke(data, null);
            Check(callbacks == before + 1, "Unprepared VS Roofing data must request world-dependent migration");
            var tree = new TreeAttribute();
            Capture.GetMethod("PrepareRoofPreviewTree", BindingFlags.NonPublic | BindingFlags.Static)!
                .Invoke(null, [block, tree]);
            build.SetValue(data, tree.GetInt("BuildNumber"));
            resolved.SetValue(data, tree.GetBool("RidgeShapeResolved"));
            before = callbacks;
            initialize.Invoke(data, null);
            Check(callbacks == before, "Preview initialization must not schedule VS Roofing world migration");
        }
    }

    private static T Invoke<T>(string name, params object[] args) =>
        (T)(Capture.GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, args)
            ?? throw new InvalidOperationException(name + " returned no mesh"));

    private static MeshData Tessellate(Shape shape, ITexPositionSource textures)
    {
        new ShapeTesselator(null!, null!, null!, null!).TesselateShape("special-block smoke", shape, out var mesh, textures);
        return mesh;
    }

    private static void SameVertices(MeshData actual, MeshData expected, string message)
    {
        Check(actual.VerticesCount == expected.VerticesCount && actual.VerticesCount > 0, message);
        Check(actual.xyz.Take(actual.VerticesCount * 3).Zip(expected.xyz).All(pair => Math.Abs(pair.First - pair.Second) < .00001), message);
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    internal static T Proxy<T>(System.Func<MethodInfo, object?[], object?> handler) where T : class
    {
        var result = DispatchProxy.Create<T, ApiProxy>();
        ((ApiProxy)(object)result).Handler = handler;
        return result;
    }

    public class ApiProxy : DispatchProxy
    {
        public System.Func<MethodInfo, object?[], object?> Handler = null!;
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => Handler(targetMethod!, args!);
    }

    private sealed class Textures : ITexPositionSource
    {
        public readonly HashSet<string> Keys = [];
        public Size2i AtlasSize => new(32, 32);
        public TextureAtlasPosition this[string code]
        {
            get { Keys.Add(code); return new() { x1 = 0, y1 = 0, x2 = 1, y2 = 1 }; }
        }
    }

    private sealed class Harness
    {
        public string AssetsRoot { get; }
        public ICoreClientAPI Api { get; }
        public Textures Textures { get; } = new();
        public Block? LastTextureBlock;
        private readonly Dictionary<string, Shape> shapes = [];

        public Harness(string assetsRoot)
        {
            AssetsRoot = assetsRoot;
            var logger = Proxy<ILogger>((method, args) =>
            {
                Console.WriteLine("Asset loader: " + string.Join(" ", args.Select(arg => arg?.ToString())));
                return null;
            });
            var world = Proxy<IClientWorldAccessor>((method, _) => method.Name == "get_Logger" ? logger : throw new NotSupportedException(method.Name));
            var assets = Proxy<IAssetManager>((method, args) =>
            {
                if (method.Name != "TryGet") throw new NotSupportedException(method.Name);
                var location = args[0] as AssetLocation ?? new AssetLocation((string)args[0]!);
                if (!File.Exists(Path.Combine(AssetsRoot, location.Path))) return null;
                return Proxy<IAsset>((assetMethod, _) => assetMethod.Name == "ToObject" ? Load(location) : throw new NotSupportedException(assetMethod.Name));
            });
            var tesselator = Proxy<ITesselatorAPI>((method, args) =>
            {
                if (method.Name == "GetTextureSource") { LastTextureBlock = (Block)args[0]!; return Textures; }
                if (method.Name == "TesselateBlock")
                {
                    args[1] = Tessellate(Load(((Block)args[0]!).Shape.Base), Textures);
                    return null;
                }
                if (method.Name != "TesselateShape") throw new NotSupportedException(method.Name);
                var shape = (Shape)args[1]!;
                ITexPositionSource source;
                Vec3f? rotation;
                if (args[0] is TesselationMetaData meta) { source = meta.TexSource; rotation = meta.Rotation; }
                else if (args[0] is string) { source = (ITexPositionSource)args[3]!; rotation = (Vec3f?)args[4]; }
                else { LastTextureBlock = (Block)args[0]!; source = Textures; rotation = (Vec3f?)args[3]; }
                var mesh = Tessellate(shape, source);
                if (rotation != null) mesh.Rotate(new Vec3f(.5f, .5f, .5f), rotation.X * GameMath.DEG2RAD, rotation.Y * GameMath.DEG2RAD, rotation.Z * GameMath.DEG2RAD);
                args[2] = mesh;
                return null;
            });
            Api = Proxy<ICoreClientAPI>((method, _) => method.Name switch
            {
                "get_Assets" => assets,
                "get_Tesselator" => tesselator,
                "get_World" => world,
                "get_Logger" => logger,
                _ => throw new NotSupportedException(method.Name)
            });
        }

        public Shape Load(AssetLocation location)
        {
            if (!shapes.TryGetValue(location.Path, out var shape))
                shapes[location.Path] = shape = JObject.Parse(File.ReadAllText(Path.Combine(AssetsRoot, location.Path))).ToObject<Shape>()!;
            return shape;
        }
    }

    private sealed class RoofWithoutNeighbors : BlockEntity
    {
        public MeshData GenerateRoofMesh(ITesselatorAPI _) => CubeMeshUtil.GetCubeFace(BlockFacing.UP);
        public MeshData GenerateFenceConnectMesh(ITesselatorAPI _) => throw new InvalidOperationException("Missing neighbor");
    }

    private class LegacyRoof : BlockEntity
    {
        private readonly MeshData roof = CubeMeshUtil.GetCubeFace(BlockFacing.UP);
        private MeshData GenerateRoofMesh(ITesselatorAPI _) => roof;
        private MeshData GenerateFenceConnectMesh(ITesselatorAPI _) => CubeMeshUtil.GetCubeFace(BlockFacing.NORTH);
        private MeshData GeneratePlantMesh(ITesselatorAPI _) => CubeMeshUtil.GetCubeFace(BlockFacing.EAST);
    }

    private sealed class MigratingRoof : BlockEntity
    {
        public MigratingRoof RoofData => this;
        private bool hasFrame, hasCover;
        private ItemStack frame = null!;
        public ItemStack FrameStack
        {
            get => frame;
            set { frame = value; hasFrame = value.Id == 2599; }
        }
        public List<ItemStack> Materials { get; } = [];
        public void SetMaterials(List<ItemStack> materials) => hasCover = materials.Single().Id == 2599;
        private string direction = "north";
        private bool migrate;
        public override void FromTreeAttributes(ITreeAttribute tree, IWorldAccessor world)
        {
            base.FromTreeAttributes(tree, world);
            var oldItem = new Item(tree.GetInt("Frame")) { Code = new AssetLocation("game:ore-bountiful-ilmenite-kimberlite") };
            FrameStack = new ItemStack(oldItem);
            Materials.Add(new ItemStack(oldItem));
            SetMaterials(Materials);
            direction = tree.GetString("direction");
            var build = tree.GetInt("BuildNumber");
            migrate = (build >= 0 && build != 1)
                || (tree.GetInt("Type") == 2 && !tree.GetBool("RidgeShapeResolved"));
        }
        public override void OnLoadCollectibleMappings(IWorldAccessor world, Dictionary<int, AssetLocation> blocks,
            Dictionary<int, AssetLocation> items, int seed, bool resolveImports)
        {
            FrameStack.FixMapping(blocks, items, world);
            Materials.Single().FixMapping(blocks, items, world);
        }
        public override void Initialize(ICoreAPI api)
        {
            Check(hasFrame && hasCover, "The roof needs the mapped frame and cover variants before loading textures");
            Api = api;
            // Legacy roofs recalculate immediately against unrelated neighbors.
            if (migrate) direction = BlockFacing.FromCode(direction).Opposite.Code;
        }
        public MeshData GenerateRoofMesh(ITesselatorAPI _) => CubeMeshUtil.GetCubeFace(BlockFacing.FromCode(direction));
    }

    private sealed class CachedContainer : BlockEntityGenericTypedContainer
    {
        public readonly MeshData Cached = CubeMeshUtil.GetCubeFace(BlockFacing.NORTH);
        private MeshData GenMesh() => Cached;
    }

    private sealed class ModernRoof : BlockEntity
    {
        public RoofData RoofData { get; } = new();
    }

    private sealed class RoofData
    {
        public MeshData GenerateRoofMesh(ITesselatorAPI _) => CubeMeshUtil.GetCubeFace(BlockFacing.UP);
        public MeshData GenerateFenceConnectMesh(ITesselatorAPI _) => CubeMeshUtil.GetCubeFace(BlockFacing.NORTH);
        public MeshData GeneratePlantMesh(ITesselatorAPI _) => CubeMeshUtil.GetCubeFace(BlockFacing.EAST);
    }
}
