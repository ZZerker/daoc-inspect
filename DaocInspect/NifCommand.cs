using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.RegularExpressions;
using DaocClient;
using Mpk;
using Niflib;
using NifUtil;
using NifUtil.Classes;

namespace DaocInspect
{
    /// <summary>
    /// Dumps a NIF the way the renderer sees it: nodes it skips, textures it draws, vertex colors it keeps or drops
    /// </summary>
    internal static class NifCommand
    {
        private static readonly string[] IndexNames = { "Texture1Index", "Texture2Index", "DarkIndex", "DetailIndex" };

        private static readonly string[] ModelMagics = { "Gamebryo File Format", "NetImmerse File Format" };

        private const float NO_TIME = 1e30f;

        public sealed record TextureSlot(string Slot, string Texture, uint UvSet);

        public sealed record SourceTexture(uint Ref, string File, string Embedded);

        public sealed record MaterialInfo(string Name, string Ambient, string Diffuse, string Specular, string Emissive, float Glossiness, float Alpha);

        public sealed record AlphaInfo(string Flags, bool Blend, int Source, int Destination, bool Test, int Threshold, bool Additive);

        public sealed record VertexColorInfo(int Count, uint? VertexMode, uint? LightingMode, string Dominant, double DominantShare, bool Dropped, bool Drawn, int Tinted, string MostTinted);

        public sealed record MeshInfo(int Vertices, int Triangles, string Min, string Max, string Texture1, string Texture2, string DarkMap, List<TextureSlot> Slots,
                                      Dictionary<string, uint> Indexes, MaterialInfo Material, AlphaInfo Alpha, VertexColorInfo VertexColors, bool WaterProxy, bool Additive);

        public sealed record NodeInfo(int Depth, string Type, string Name, string Flags, string Skip, List<string> Extra, MeshInfo Mesh);

        public sealed record KeyframeInfo(uint Ref, uint OwnerRef, string Target, string Extra, string OwnerType, bool ByChainOrder,
                                          float StartTime, float StopTime,
                                          int RotationKeys, string RotationInterp, int PositionKeys, string PositionInterp,
                                          int ScaleKeys, string ScaleInterp, uint RotationKeyType, uint? RotationOrder);

        public sealed record ControllerInfo(uint Ref, string Type, uint? TargetRef, string TargetName, string TargetType, string Flags, int CycleType, bool Active,
                                            float? Frequency, float? Phase, float? StartTime, float? StopTime);

        public sealed record TextKeyInfo(uint Ref, string Name, float Time, string Text);

        public sealed record PropertyInfo(uint Ref, string Type, string Name, string Flags, uint? ZCompareMode, bool? StencilEnabled, string StencilFunction, uint? StencilRef,
                                          uint? StencilMask, string FailAction, string ZFailAction, string PassAction, string FaceDrawMode,
                                          string EffectType, string CoordGenType, string TextureFiltering, string TextureClamping, string EffectTexture);

        public sealed record Report(string Archive, string Entry, string Header, string ProxyOf, List<string> Copies, Dictionary<string, int> Blocks,
                                    List<SourceTexture> Textures, List<NodeInfo> Nodes, List<string> Extracted, List<KeyframeInfo> Keyframes,
                                    List<ControllerInfo> Controllers, List<TextKeyInfo> TextKeys, List<PropertyInfo> Properties);

        public static int Run(Options options)
        {
            var target = options.Positional(1, "archive, .nif file or model name");
            var zoneId = options.Get("zone") == null ? null : Client.ZoneId(options.Get("zone"));
            var (path, model, proxyOf, copies) = Locate(target, zoneId, options);

            byte[] bytes;
            string entryName;
            if (IsArchive(path))
            {
                using var archive = MpkArchive.Open(path);
                var entry = PickEntry(archive, model, options.Positional(2))
                            ?? throw new FileNotFoundException($"No NIF entry in {path}: {string.Join(", ", archive.Entries.Select(e => e.Name))}");
                bytes = archive.ReadBytes(entry);
                entryName = entry.Name;
            }
            else
            {
                bytes = File.ReadAllBytes(path);
                entryName = Path.GetFileName(path);
            }

            NiFile nif;
            try
            {
                nif = new NiFile(new BinaryReader(new MemoryStream(bytes)));
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                throw new InvalidDataException($"Niflib cannot read {entryName} ({HeaderLine(bytes)}): {ex.Message}");
            }

            var report = Build(nif, path, entryName, HeaderLine(bytes), proxyOf, copies, options.Get("extract-textures"), Path.GetFileNameWithoutExtension(entryName));
            if (options.Json)
            {
                Output.Json(report);
            }
            else
            {
                Print(report);
            }
            return 0;
        }

        /// <summary>
        /// A file path (as given or in the game folder), else a model name looked up like the renderer does
        /// </summary>
        private static (string Path, string Model, string ProxyOf, List<string> Copies) Locate(string target, string zoneId, Options options)
        {
            if (File.Exists(target) || (!Path.IsPathRooted(target) && Path.GetExtension(target).ToLowerInvariant() is ".npk" or ".mpk" && File.Exists(ClientFiles.Resolve(Client.Resolve(options), target))))
            {
                var path = Client.ResolveFile(target, options);
                return (path, Path.GetFileNameWithoutExtension(path), null, null);
            }

            var game = Client.Resolve(options);
            var model = Path.GetFileNameWithoutExtension(ClientFiles.FileName(target));
            string zoneDirectory = null;
            string proxyOf = null;
            if (zoneId != null)
            {
                zoneDirectory = ClientLayout.FindZoneDirectory(game, zoneId) ?? throw new UsageException($"Zone {zoneId} not found in {game}");
                var proxy = ReadProxy(ClientFiles.Resolve(zoneDirectory, $"dat{zoneId}.mpk"), model);
                if (proxy != null)
                {
                    proxyOf = model;
                    model = Path.GetFileNameWithoutExtension(ClientFiles.FileName(proxy));
                }
            }

            var folders = ClientLayout.NifFolders(game, zoneDirectory);
            var copies = folders.Select(folder => ClientFiles.Resolve(game, Path.Combine(Client.Relative(game, folder), model + ".npk"))).Where(File.Exists).ToList();
            if (copies.Count == 0)
            {
                // a loose animation under the game folder (anims\WLF_IDLE.kfa) has no .npk to find
                var loose = ClientFiles.Resolve(game, target);
                if (File.Exists(loose))
                {
                    return (Path.GetFullPath(loose), model, null, null);
                }
                throw new FileNotFoundException($"{model}.npk not found in: {string.Join("; ", folders)}{(zoneId == null ? " (zone models need --zone)" : "")}");
            }

            // Same choice as FixturesLoader.FindNifArchive: zone 002 ships NIF 3.03 copies Niflib cannot read
            var chosen = copies.Count == 1 ? copies[0] : copies.FirstOrDefault(copy => IsReadable(copy, model)) ?? copies[0];
            return (chosen, model, proxyOf, copies.Count > 1 ? copies : null);
        }

        private static MpkEntry PickEntry(MpkArchive archive, string model, string entryName)
        {
            if (entryName != null)
            {
                return archive.Find(entryName) ?? throw new FileNotFoundException($"{entryName} not in {archive.Name}");
            }
            return archive.Find(model + ".nif") ?? archive.Entries.FirstOrDefault(e => e.Name.EndsWith(".nif", StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>
        /// Archive or model by the first bytes: a loose .kfa holds a NIF although its extension says nothing of it
        /// </summary>
        private static bool IsArchive(string path)
        {
            var head = new byte[24];
            int read;
            using (var stream = File.OpenRead(path))
            {
                read = stream.Read(head, 0, head.Length);
            }
            if (read < head.Length)
            {
                throw new InvalidDataException($"{path} is too small to be an archive or a model ({read} bytes)");
            }

            var text = Encoding.ASCII.GetString(head);
            if (text.StartsWith("MPAK", StringComparison.Ordinal))
            {
                return true;
            }
            if (ModelMagics.Any(magic => text.StartsWith(magic, StringComparison.Ordinal)))
            {
                return false;
            }
            throw new InvalidDataException($"{path} is neither an MPAK archive nor a NIF/KFA file (starts with \"{text.TrimEnd('\0')}\")");
        }

        /// <summary>
        /// Keyframes of every NiKeyframeController in the file: the animated nodes of a .kfa are not children of the root
        /// </summary>
        private static List<KeyframeInfo> DescribeKeyframes(NiFile nif)
        {
            var controllers = nif.ObjectsByRef.Where(pair => pair.Value is NiKeyframeController).OrderBy(pair => pair.Key).ToList();
            if (controllers.Count == 0)
            {
                return null;
            }
            var nodes = nif.ObjectsByRef.Where(pair => pair.Value is NiAVObject).OrderBy(pair => pair.Key).ToList();
            return controllers.Select((pair, index) => DescribeKeyframe(nif, pair.Key, (NiKeyframeController)pair.Value, nodes, index)).ToList();
        }

        /// <summary>
        /// Niflib leaves some references unresolved (the target of a .kfa controller among them), so look the ref id up itself
        /// </summary>
        private static T Resolve<T>(NiFile nif, NiRef<T> reference) where T : NiObject
        {
            if (reference == null || !reference.IsValid())
            {
                return null;
            }
            if (reference.Object != null)
            {
                return reference.Object;
            }
            return nif.ObjectsByRef.TryGetValue(reference.RefId, out var found) ? found as T : null;
        }

        /// <summary>
        /// The node a controller animates: its Target when the file names one, else the node at the same step of the block
        /// lists: a .kfa has no target references at all (verified on anims\WLF_IDLE.kfa: every Target is 0xFFFFFFFF)
        /// </summary>
        private static (NiObjectNET Node, uint Ref, bool ByChainOrder) AnimatedNode(NiFile nif, NiKeyframeController controller, List<KeyValuePair<uint, NiObject>> nodes, int index)
        {
            var target = Resolve(nif, controller.Target);
            if (target != null)
            {
                return (target, controller.Target.RefId, false);
            }
            return index < nodes.Count ? ((NiObjectNET)nodes[index].Value, nodes[index].Key, true) : (null, NiFile.INVALID_REF, false);
        }

        /// <summary>
        /// The node's first NiStringExtraData: in a .kfa that is the decimal animnode.dat index of the bone it animates, in a model file any other note
        /// </summary>
        private static string ExtraString(NiFile nif, NiObjectNET node)
        {
            if (node?.ExtraData == null)
            {
                return null;
            }
            foreach (var reference in node.ExtraData)
            {
                if (Resolve(nif, reference) is NiStringExtraData text && !string.IsNullOrEmpty(text.StringData?.Value))
                {
                    // some notes span several lines (bfarmhouse: "LODDistance = 0.0\nMapChannel:6 = backup of 1")
                    return Regex.Replace(text.StringData.Value, @"\s+", " ").Trim();
                }
            }
            return null;
        }


        private static KeyframeInfo DescribeKeyframe(NiFile nif, uint refId, NiKeyframeController controller, List<KeyValuePair<uint, NiObject>> nodes, int index)
        {
            var data = Resolve(nif, controller.Data);
            var rotations = data?.Rotations;

            var rotationKeys = data?.QuaternionKeys?.Length ?? 0;
            // Niflib reads the order word of a type 4 key as UnkownFloat: reinterpret its bits
            uint? rotationOrder = null;
            if (data != null && data.KeyType == eKeyType.XYZ_ROTATION_KEY)
            {
                rotationOrder = BitConverter.SingleToUInt32Bits(data.UnkownFloat);
            }
            var rotationInterp = Interpolation(data?.KeyType ?? default);
            if (rotations != null)
            {
                // XYZ euler keys: one group per axis, the key type says so and no quaternion group was read
                rotationKeys = rotations.Sum(group => group?.Values?.Length ?? 0);
                rotationInterp = string.Join("/", rotations.Select(group => Interpolation(group?.Interpolation ?? default)).Distinct());
            }

            var animated = AnimatedNode(nif, controller, nodes, index);
            var translations = data?.Translations;
            var scales = data?.Scales;
            return new KeyframeInfo(refId, animated.Ref, animated.Node?.Name?.Value, ExtraString(nif, animated.Node), animated.Node?.GetType().Name, animated.ByChainOrder,
                                    controller.StartTime, controller.StopTime,
                                    rotationKeys, rotationInterp,
                                    translations?.Values?.Length ?? 0, Interpolation(translations?.Interpolation ?? default),
                                    scales?.Values?.Length ?? 0, Interpolation(scales?.Interpolation ?? default),
                                    data == null ? 0 : (uint)data.KeyType, rotationOrder);
        }

        private static float? Finite(float value)
        {
            if (float.IsFinite(value))
            {
                return value;
            }
            return null;
        }

        private static List<ControllerInfo> DescribeControllers(NiFile nif)
        {
            var list = new List<ControllerInfo>();
            foreach (var pair in nif.ObjectsByRef.Where(p => p.Value is NiTimeController).OrderBy(p => p.Key))
            {
                var controller = (NiTimeController)pair.Value;
                var target = Resolve(nif, controller.Target);
                uint? targetRef = controller.Target != null && controller.Target.IsValid() ? controller.Target.RefId : null;
                list.Add(new ControllerInfo(pair.Key, controller.GetType().Name, targetRef, target?.Name?.Value, target?.GetType().Name,
                                            "0x" + controller.Flags.ToString("X4"), controller.Flags & 6, (controller.Flags & 8) != 0,
                                            Finite(controller.Frequency), Finite(controller.Phase), Finite(controller.StartTime), Finite(controller.StopTime)));
            }
            return list.Count == 0 ? null : list;
        }

        private static List<TextKeyInfo> DescribeTextKeys(NiFile nif)
        {
            var list = new List<TextKeyInfo>();
            foreach (var pair in nif.ObjectsByRef.Where(p => p.Value is NiTextKeyExtraData).OrderBy(p => p.Key))
            {
                var extra = (NiTextKeyExtraData)pair.Value;
                foreach (var key in extra.TextKeys ?? Array.Empty<StringKey>())
                {
                    list.Add(new TextKeyInfo(pair.Key, extra.Name?.Value, key.Time, key.Value?.Value));
                }
            }
            return list.Count == 0 ? null : list;
        }

        /// <summary>
        /// Z buffer, stencil and texture effect blocks of the file, whichever node holds them
        /// </summary>
        private static List<PropertyInfo> DescribeProperties(NiFile nif)
        {
            var list = new List<PropertyInfo>();
            foreach (var pair in nif.ObjectsByRef.OrderBy(p => p.Key))
            {
                switch (pair.Value)
                {
                    case NiZBufferProperty z:
                        list.Add(new PropertyInfo(pair.Key, nameof(NiZBufferProperty), z.Name?.Value, "0x" + z.Flags.ToString("X4"), z.ZCompareMode,
                                                  null, null, null, null, null, null, null, null, null, null, null, null, null));
                        break;
                    case NiStencilProperty st:
                        list.Add(new PropertyInfo(pair.Key, nameof(NiStencilProperty), st.Name?.Value, "0x" + st.Flags.ToString("X4"), null,
                                                  st.IsStencilEnabled, st.StencilFunction.ToString(), st.StencilRef, st.StencilMask, st.FailAction.ToString(),
                                                  st.ZFailAction.ToString(), st.PassAction.ToString(), (uint)st.FaceDrawMode + " " + st.FaceDrawMode,
                                                  null, null, null, null, null));
                        break;
                    case NiTextureEffect fx:
                        list.Add(new PropertyInfo(pair.Key, nameof(NiTextureEffect), fx.Name?.Value, null, null, null, null, null, null, null, null, null, null,
                                                  fx.EffectType.ToString(), fx.CoordGenType.ToString(), fx.TextureFiltering.ToString(), fx.TextureClamping.ToString(),
                                                  Resolve(nif, fx.SourceTexture)?.FileName?.Value));
                        break;
                }
            }
            return list.Count == 0 ? null : list;
        }

        private static string Interpolation(eKeyType type)
        {
            return Enum.IsDefined(typeof(eKeyType), type) ? type.ToString() : (uint)type + " (none)";
        }

        /// <summary>
        /// A controller without keys holds the float extremes instead of a time range
        /// </summary>
        private static string Time(float seconds)
        {
            return Math.Abs(seconds) > NO_TIME ? "unset" : seconds.ToString("0.###");
        }

        private static bool IsReadable(string archivePath, string model)
        {
            using var archive = MpkArchive.Open(archivePath);
            var entry = PickEntry(archive, model, null);
            var match = entry == null ? Match.Empty : Regex.Match(HeaderLine(archive.ReadBytes(entry)), @"Version (\d+)\.");
            return match.Success && int.Parse(match.Groups[1].Value) >= 4;
        }

        private static string HeaderLine(byte[] bytes)
        {
            var length = Array.IndexOf(bytes, (byte)'\n', 0, Math.Min(bytes.Length, 80));
            return Encoding.ASCII.GetString(bytes, 0, length < 0 ? Math.Min(bytes.Length, 40) : length).Trim();
        }

        /// <summary>
        /// NIFPROXY.csv in the dat archive: original, replacement, flag
        /// </summary>
        private static string ReadProxy(string datArchive, string model)
        {
            using var archive = MpkArchive.Open(datArchive);
            if (!archive.Contains("NIFPROXY.csv"))
            {
                return null;
            }
            foreach (var line in Encoding.Latin1.GetString(archive.ReadBytes("NIFPROXY.csv")).Split('\n'))
            {
                var fields = line.Split(',').Select(f => f.Trim()).ToArray();
                if (fields.Length >= 2 && fields[1].Length > 0 && Path.GetFileNameWithoutExtension(ClientFiles.FileName(fields[0])).Equals(model, StringComparison.OrdinalIgnoreCase))
                {
                    return fields[1];
                }
            }
            return null;
        }

        private static Report Build(NiFile nif, string path, string entryName, string header, string proxyOf, List<string> copies, string extractFolder, string model)
        {
            var converter = new ConvertPoly(nif) { StoreTexture = (id, dds) => $"embedded #{id}" };
            var nodes = new List<NodeInfo>();
            Walk(nif.FindRoot(), 0, false, converter, nodes);

            var textures = nif.ObjectsByRef.OrderBy(pair => pair.Key).Where(pair => pair.Value is NiSourceTexture)
                .Select(pair => Describe(pair.Key, (NiSourceTexture)pair.Value)).ToList();
            var blocks = nif.ObjectsByRef.Values.GroupBy(o => o.GetType().Name).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).ToDictionary(g => g.Key, g => g.Count());
            var extracted = extractFolder == null ? null : Extract(nif, extractFolder, model);
            return new Report(path, entryName, header, proxyOf, copies, blocks, textures, nodes, extracted, DescribeKeyframes(nif),
                              DescribeControllers(nif), DescribeTextKeys(nif), DescribeProperties(nif));
        }

        private static void Walk(NiAVObject node, int depth, bool parentSkipped, ConvertPoly converter, List<NodeInfo> nodes)
        {
            var skip = NifUtil.Classes.Convert.GetSkipReason(node) ?? (parentSkipped ? "parent skipped" : null);
            var mesh = node is NiGeometry geometry && geometry.Data.IsValid() ? DescribeMesh(geometry, geometry.Data.Object, converter) : null;
            nodes.Add(new NodeInfo(depth, node.GetType().Name, node.Name?.Value ?? "", "0x" + node.Flags.ToString("X4"), skip, DescribeExtra(node), mesh));

            if (node is NiNode parent)
            {
                foreach (var child in parent.Children.Where(c => c.IsValid()))
                {
                    Walk(child.Object, depth + 1, skip != null, converter, nodes);
                }
            }
        }

        private static List<string> DescribeExtra(NiAVObject node)
        {
            var extra = node.ExtraData.Where(e => e.IsValid()).Select(e => e.Object switch
            {
                NiIntegerExtraData integer => $"{integer.Name?.Value}={integer.Data}",
                NiStringExtraData text => $"{text.Name?.Value}=\"{text.StringData?.Value}\"",
                _ => $"{e.Object.GetType().Name} {e.Object.Name?.Value}"
            }).ToList();
            return extra.Count == 0 ? null : extra;
        }

        private static MeshInfo DescribeMesh(NiGeometry node, NiGeometryData data, ConvertPoly converter)
        {
            var vertices = data.Vertices ?? Array.Empty<Vector3>();
            string min = null, max = null;
            if (vertices.Length > 0)
            {
                var world = converter.ComputeWorldMatrix(node);
                var points = vertices.Select(v => NumericsTransform.TransformCoordinate(v, world)).ToList();
                min = Point(points.Aggregate(Vector3.Min));
                max = Point(points.Aggregate(Vector3.Max));
            }

            var drawn = converter.GetTextures(node);
            var texturing = FindProperty<NiTexturingProperty>(node);
            var indexes = new Dictionary<string, uint>();
            foreach (var name in IndexNames)
            {
                if (ConvertPoly.TryGetIndex(node, name, out var value))
                {
                    indexes[name] = value;
                }
            }

            return new MeshInfo(vertices.Length, (data as NiTriBasedGeomData)?.NumTriangles ?? 0, min, max, drawn.Texture1?.Name, drawn.Texture2?.Name, drawn.Dark?.Name,
                                texturing == null ? null : DescribeSlots(texturing), indexes.Count == 0 ? null : indexes, DescribeMaterial(node), DescribeAlpha(node),
                                DescribeVertexColors(node, data), IsWaterProxy(node), ConvertPoly.IsAdditive(node));
        }

        private static List<TextureSlot> DescribeSlots(NiTexturingProperty texturing)
        {
            var slots = new List<TextureSlot>();
            void Add(string slot, TexDesc description)
            {
                // TexDesc references are not resolved by Niflib, look them up like ConvertPoly.GetTexture
                if (description?.Source != null && texturing.File.ObjectsByRef.TryGetValue(description.Source.RefId, out var source) && source is NiSourceTexture texture)
                {
                    slots.Add(new TextureSlot(slot, SourceName(description.Source.RefId, texture), description.UVSetIndex));
                }
            }

            Add("base", texturing.BaseTexture);
            Add("dark", texturing.DarkTexture);
            Add("detail", texturing.DetailTexture);
            Add("gloss", texturing.GlossTexture);
            Add("glow", texturing.GlowTexture);
            Add("bump", texturing.BumpMapTexture);
            Add("decal0", texturing.Decal0Texture);
            Add("decal1", texturing.Decal1Texture);
            Add("decal2", texturing.Decal2Texture);
            Add("decal3", texturing.Decal3Texture);
            foreach (var map in texturing.ShaderTextures.Where(m => m?.Map != null))
            {
                Add($"shader {map.MapID}", map.Map);
            }
            return slots;
        }

        private static string SourceName(uint refId, NiSourceTexture source)
        {
            return source.FileName?.Value is { Length: > 0 } file ? file : $"embedded #{refId}";
        }

        private static MaterialInfo DescribeMaterial(NiAVObject node)
        {
            var material = FindProperty<NiMaterialProperty>(node);
            return material == null ? null : new MaterialInfo(material.Name?.Value, Color(material.AmbientColor), Color(material.DiffuseColor), Color(material.SpecularColor),
                                                              Color(material.EmissiveColor), material.Glossiness, material.Alpha);
        }

        /// <summary>
        /// NiAlphaProperty flags: bit 0 blending, bits 1 to 4 source factor, 5 to 8 destination factor, bit 9 alpha test
        /// </summary>
        private static AlphaInfo DescribeAlpha(NiAVObject node)
        {
            var alpha = FindProperty<NiAlphaProperty>(node);
            if (alpha == null)
            {
                return null;
            }
            var flags = alpha.Flags;
            return new AlphaInfo("0x" + flags.ToString("X4"), (flags & 1) != 0, (flags >> 1) & 0xF, (flags >> 5) & 0xF, ((flags >> 9) & 1) != 0, alpha.Threshold, ConvertPoly.IsAdditive(node));
        }

        private static VertexColorInfo DescribeVertexColors(NiAVObject node, NiGeometryData data)
        {
            var colors = data.HasVertexColors ? data.VertexColors : null;
            if (colors == null || colors.Length == 0)
            {
                return null;
            }
            var property = FindProperty<NiVertexColorProperty>(node);
            var (dominant, share, dropped) = ConvertPoly.AnalyzeLighting(colors);
            // Same test as ConvertPoly.GetVertexColors
            var drawn = property?.VertexMode == 2 && colors.Length == (data.Vertices?.Length ?? 0) && !dropped;
            // Red far below green and blue tints the texture cyan
            var tinted = colors.Where(c => Math.Min(c.Green, c.Blue) - c.Red > 0.2f).OrderByDescending(c => Math.Min(c.Green, c.Blue) - c.Red).ToArray();
            var mostTinted = tinted.Length == 0 ? null : Output.Color(tinted[0].Red, tinted[0].Green, tinted[0].Blue);
            return new VertexColorInfo(colors.Length, property?.VertexMode, property?.LightingMode, Output.Color(dominant.Red, dominant.Green, dominant.Blue), Math.Round(share, 3), dropped, drawn, tinted.Length, mostTinted);
        }

        // Same test as ConvertPoly.MarkWaterProxy
        private static bool IsWaterProxy(NiAVObject node)
        {
            var named = ConvertPoly.IsWaterProxyName(ConvertPoly.GetMaterialName(node));
            for (var current = node; current != null && !named; current = current.Parent)
            {
                named = ConvertPoly.IsWaterProxyName(current.Name?.Value);
            }
            return named;
        }

        private static SourceTexture Describe(uint refId, NiSourceTexture source)
        {
            string embedded = null;
            if (source.InternalTexture != null && source.InternalTexture.IsValid() && source.InternalTexture.Object != null)
            {
                var data = source.InternalTexture.Object;
                var size = data.MipMaps?.Length > 0 ? $"{data.MipMaps[0].Width}x{data.MipMaps[0].Height}" : "?";
                var palette = data.Palette != null && data.Palette.IsValid() ? ", palette" : "";
                embedded = $"{data.PixelFormat} {size} {data.BitsPerPixel} bpp{palette}, {data.NumMipMaps} mips";
            }
            return new SourceTexture(refId, source.FileName?.Value is { Length: > 0 } file ? file : null, embedded);
        }

        private static List<string> Extract(NiFile nif, string folder, string model)
        {
            Directory.CreateDirectory(folder);
            var written = new List<string>();
            foreach (var (refId, source) in nif.ObjectsByRef.Where(p => p.Value is NiSourceTexture).Select(p => (p.Key, (NiSourceTexture)p.Value)))
            {
                if (source.InternalTexture == null || !source.InternalTexture.IsValid() || source.InternalTexture.Object == null)
                {
                    continue;
                }
                var dds = EmbeddedTexture.ToDds(source.InternalTexture.Object);
                if (dds == null)
                {
                    Console.Error.WriteLine($"Embedded texture #{refId}: pixel format {source.InternalTexture.Object.PixelFormat} not supported by EmbeddedTexture");
                    continue;
                }
                var target = Path.GetFullPath(Path.Combine(folder, $"{model}_{refId}.dds"));
                File.WriteAllBytes(target, dds);
                written.Add(target);
            }
            return written;
        }

        private static T FindProperty<T>(NiAVObject node) where T : NiProperty
        {
            for (var current = node; current != null; current = current.Parent)
            {
                foreach (var property in current.Properties)
                {
                    if (property.IsValid() && property.Object is T match)
                    {
                        return match;
                    }
                }
            }
            return null;
        }

        private static string Color(Color3 color)
        {
            return Output.Color(color.Red, color.Green, color.Blue);
        }

        private static string Point(Vector3 point)
        {
            return $"{point.X:F0},{point.Y:F0},{point.Z:F0}";
        }

        private static void Print(Report report)
        {
            Console.WriteLine($"{report.Archive} > {report.Entry}  ({report.Header})");
            if (report.ProxyOf != null)
            {
                Console.WriteLine($"NIFPROXY.csv: {report.ProxyOf} is replaced by this model");
            }
            if (report.Copies != null)
            {
                Console.WriteLine($"Other copies: {string.Join("; ", report.Copies.Where(c => c != report.Archive))}");
            }
            Console.WriteLine("Blocks: " + string.Join(", ", report.Blocks.Select(b => $"{b.Key} x{b.Value}")));

            if (report.Keyframes != null)
            {
                Console.WriteLine($"Keyframes ({report.Keyframes.Count} NiKeyframeController):");
                foreach (var keyframe in report.Keyframes)
                {
                    var animated = keyframe.OwnerRef == NiFile.INVALID_REF ? "no animated node"
                                   : $"#{keyframe.OwnerRef} {keyframe.OwnerType} \"{keyframe.Target}\"" + (keyframe.Extra == null ? string.Empty : $" extra \"{keyframe.Extra}\"")
                                     + (keyframe.ByChainOrder ? " (chain order)" : string.Empty);
                    Console.WriteLine($"  #{keyframe.Ref} -> {animated}  {Time(keyframe.StartTime)} .. {Time(keyframe.StopTime)} s");
                    Console.WriteLine($"    rotation {keyframe.RotationKeys} keys {keyframe.RotationInterp}, position {keyframe.PositionKeys} keys {keyframe.PositionInterp}, scale {keyframe.ScaleKeys} keys {keyframe.ScaleInterp}");
                }
            }

            if (report.Controllers != null)
            {
                Console.WriteLine($"Controllers ({report.Controllers.Count}):");
                foreach (var c in report.Controllers)
                {
                    Console.WriteLine($"  #{c.Ref} {c.Type} -> {c.TargetType} \"{c.TargetName}\" flags {c.Flags} cycle {c.CycleType} active {c.Active} freq {c.Frequency} phase {c.Phase} {c.StartTime} .. {c.StopTime}");
                }
            }
            if (report.TextKeys != null)
            {
                Console.WriteLine($"Text keys ({report.TextKeys.Count}):");
                report.TextKeys.ForEach(k => Console.WriteLine($"  #{k.Ref} {k.Time:0.###} \"{k.Text}\""));
            }
            if (report.Properties != null)
            {
                Console.WriteLine("Z buffer, stencil, texture effects:");
                foreach (var p in report.Properties)
                {
                    Console.WriteLine($"  #{p.Ref} {p.Type} flags {p.Flags} zcompare {p.ZCompareMode} stencil {p.StencilEnabled} {p.StencilFunction} face {p.FaceDrawMode} effect {p.EffectType} coordgen {p.CoordGenType}");
                }
            }

            if (report.Textures.Count > 0)
            {
                Console.WriteLine("Textures:");
                foreach (var texture in report.Textures)
                {
                    Console.WriteLine($"  #{texture.Ref} " + (texture.Embedded != null ? $"embedded {texture.Embedded}" : texture.File));
                }
            }

            Console.WriteLine("Nodes:");
            foreach (var node in report.Nodes)
            {
                var indent = new string(' ', 2 + node.Depth * 2);
                Console.WriteLine($"{indent}{node.Type} \"{node.Name}\" {node.Flags}{(node.Skip == null ? "" : $"  [skipped: {node.Skip}]")}");
                if (node.Extra != null)
                {
                    Console.WriteLine($"{indent}  extra {string.Join(", ", node.Extra)}");
                }
                if (node.Mesh != null)
                {
                    PrintMesh(node.Mesh, indent + "  ");
                }
            }

            if (report.Extracted != null)
            {
                Console.WriteLine($"Extracted {report.Extracted.Count} embedded textures:");
                report.Extracted.ForEach(file => Console.WriteLine("  " + file));
            }
        }

        private static void PrintMesh(MeshInfo mesh, string indent)
        {
            Console.WriteLine($"{indent}mesh {mesh.Vertices} vertices, {mesh.Triangles} triangles, {mesh.Min} .. {mesh.Max}");
            var drawn = mesh.Texture1 == null ? "no texture (material color)" : mesh.Texture1 + (mesh.Texture2 == null ? "" : " + " + mesh.Texture2);
            Console.WriteLine($"{indent}draws {drawn}{(mesh.DarkMap == null ? "" : ", dark map " + mesh.DarkMap)}");
            if (mesh.Slots != null && mesh.Slots.Count > 0)
            {
                Console.WriteLine($"{indent}slots {string.Join(", ", mesh.Slots.Select(s => $"{s.Slot}={s.Texture} (uv {s.UvSet})"))}");
            }
            if (mesh.Indexes != null)
            {
                Console.WriteLine($"{indent}indexes {string.Join(", ", mesh.Indexes.Select(i => $"{i.Key}={i.Value}"))}");
            }
            if (mesh.Material != null)
            {
                var material = mesh.Material;
                Console.WriteLine($"{indent}material \"{material.Name}\" ambient {material.Ambient} diffuse {material.Diffuse} specular {material.Specular} emissive {material.Emissive} gloss {material.Glossiness:F1} alpha {material.Alpha:F2}");
            }
            if (mesh.Alpha != null)
            {
                var alpha = mesh.Alpha;
                Console.WriteLine($"{indent}alpha {alpha.Flags} blend {alpha.Blend} src {alpha.Source} dst {alpha.Destination} test {alpha.Test} threshold {alpha.Threshold}{(alpha.Additive ? ", additive (left out)" : "")}");
            }
            if (mesh.VertexColors != null)
            {
                var colors = mesh.VertexColors;
                var mode = colors.VertexMode == null ? "no NiVertexColorProperty" : $"vertex mode {colors.VertexMode}, lighting mode {colors.LightingMode}";
                var verdict = colors.VertexMode != 2 ? "not drawn (needs vertex mode 2)" : colors.Drawn ? "drawn as lighting" : "dropped (flat or dark base)";
                Console.WriteLine($"{indent}vertex colors {colors.Count}, {mode}, most common {colors.Dominant} on {colors.DominantShare * 100:F0}%{(colors.Tinted == 0 ? "" : $", {colors.Tinted} cyan tinted (up to {colors.MostTinted})")}: {verdict}; dungeons without [dungeonfix] catacombs_usevertex_emittance draw none");
            }
            if (mesh.WaterProxy)
            {
                Console.WriteLine($"{indent}water proxy (drawn last, only over covered pixels)");
            }
        }
    }
}
