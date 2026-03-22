//// See https://aka.ms/new-console-template for more information
//Console.WriteLine("Hello, World!");


using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Console;
using Microsoft.Isam.Esent.Interop;
using SharpGLTF.Geometry.VertexTypes;
//SharpGLTF TOOLKIT
using SharpGLTF.Materials;
using SharpGLTF.Memory;
// SharpGLTF Core
using SharpGLTF.Schema2;
//SharpGLTF 3DTile
using SharpGLTF.Schema2.Tiles3D;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Xbim.Common;
using Xbim.Common.Configuration;
using Xbim.Common.Geometry;
using Xbim.Common.Step21;
using Xbim.Common.XbimExtensions;
using Xbim.Geometry;
// xBIM
using Xbim.Ifc;
using Xbim.Ifc.Extensions;
using Xbim.Ifc4.Interfaces;
using Xbim.Ifc4.MeasureResource;
using Xbim.ModelGeometry.Scene;



namespace IfcToGLTFConverter
{

    public class FeatureMeta
    {
        public int FeatureId { get; set; }
        public string Name { get; set; }
        public string Type { get; set; }

        public Dictionary<string, string> Properties { get; set; } = new();
    }

    internal class Program
    {

        private sealed class PrimitiveGroup
        {
            public readonly List<Vector3> Positions = new();
            public readonly List<Vector3> Normals = new();
            public readonly List<int> FeatureIds = new();
            public readonly List<int> Indices = new();

            public int LocalVertexBase = 0;

            public Vector4 Rgba; // material color for this group
        }

        //private readonly struct Aabb
        //{
        //    public readonly Vector3 Min;
        //    public readonly Vector3 Max;

        //    public Aabb(Vector3 min, Vector3 max)
        //    {
        //        Min = min;
        //        Max = max;
        //    }

        //    public static Aabb Empty()
        //    {
        //        return new Aabb(
        //            new Vector3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity),
        //            new Vector3(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity)
        //        );
        //    }

        //    public Aabb Encapsulate(Vector3 p)
        //    {
        //        var min = Vector3.Min(Min, p);
        //        var max = Vector3.Max(Max, p);
        //        return new Aabb(min, max);
        //    }

        //    public Aabb Expand(float pad)
        //    {
        //        var v = new Vector3(pad, pad, pad);
        //        return new Aabb(Min - v, Max + v);
        //    }

        //    public bool Contains(Vector3 p)
        //    {
        //        return p.X >= Min.X && p.X <= Max.X
        //            && p.Y >= Min.Y && p.Y <= Max.Y
        //            && p.Z >= Min.Z && p.Z <= Max.Z;
        //    }

        //    public bool Intersects(Aabb other)
        //    {
        //        return (Min.X <= other.Max.X && Max.X >= other.Min.X) &&
        //               (Min.Y <= other.Max.Y && Max.Y >= other.Min.Y) &&
        //               (Min.Z <= other.Max.Z && Max.Z >= other.Min.Z);
        //    }
        //}

        static ILoggerFactory CreateConsoleLoggerFactory()
        {
            return LoggerFactory.Create(builder =>
            {
                builder.ClearProviders();
                builder.AddConsole();
                builder.SetMinimumLevel(LogLevel.Trace);
            });
        }

        static int Main(string[] _args)
        {
            string ifcPath = null;
            string outFolder = null;

            var loggerFactory = CreateConsoleLoggerFactory();
            #pragma warning disable CS0618
            Xbim.Common.XbimLogging.LoggerFactory = loggerFactory;
            #pragma warning restore CS0618

            if (_args.Length >= 2)
            {
                ifcPath = _args[0];
                outFolder = _args[1];
            }

            while (true)
            {
                if (string.IsNullOrWhiteSpace(ifcPath) || string.IsNullOrWhiteSpace(outFolder))
                {
                    Console.Write("Select Mode 0 (Attribute Checker), 1(IFC to GLB converter), 2(Validate Ext MeshFeatures), 3(List All IFC Products) :");

                    var mode = Console.ReadLine();
                    if(mode == "0")
                    {
                        Console.Write("Enter GLB file path: ");
                        ifcPath = Console.ReadLine();
                        PrintGltfAttributes(ifcPath);
                        continue;
                    }
                    if (mode == "2")
                    {
                        Console.Write("Enter GLB file path: ");
                        ifcPath = Console.ReadLine();
                        ValidateExtMeshFeatures(ifcPath);

                        continue;
                    }
                    if (mode == "3")
                    {
                        Console.Write("Enter IFC file path: ");
                        ifcPath = Console.ReadLine();
                        DumpIfcProducts(ifcPath);
                        continue;
                    }

                    PrintUsage();

                    Console.Write("Enter IFC file path: ");
                    ifcPath = Console.ReadLine();

                    Console.Write("Enter output folder: ");
                    outFolder = Console.ReadLine();
                }

                if (ifcPath == "exit" || outFolder == "exit")
                {
                    Console.WriteLine("Input cancelled. Exiting.");
                    return 1;
                }

                ifcPath = ifcPath.Trim();
                outFolder = outFolder.Trim();

                if (!File.Exists(ifcPath))
                {
                    Console.WriteLine($"❌ File not found: {ifcPath}");
                    ifcPath = null; 
                    outFolder = null;
                    continue;
                }

                try
                {
                    Directory.CreateDirectory(outFolder);
                }
                catch
                {
                    Console.WriteLine($"❌ Invalid output folder: {outFolder}");
                    ifcPath = null;
                    outFolder = null;
                    continue;
                }

                break;
            }


            if (!File.Exists(ifcPath))
            {
                Console.WriteLine($"{ifcPath} file does not exist");
                Console.ReadKey();
                return 1;
            }


            var baseName = Path.GetFileNameWithoutExtension(ifcPath);
            var glbPath = Path.Combine(outFolder, $"{baseName}.glb");
            var metaPath = Path.Combine(outFolder, $"{baseName}.metadata.json");

            try
            {
                Console.WriteLine($"Opening IFC:{ifcPath}");
                using var model = IfcStore.Open(ifcPath);
                //var dir = model.Instances.New<Xbim.Ifc4.GeometryResource.IfcDirection>();


                DebugDumpWallsWithOpenings(model, takeWalls: 5);

                //IfcStore.ModelProviderFactory.UseGeometryServices();
                //XbimServices.Current.ConfigureServices(s => s.AddXbimToolkit(opt => {
                //    opt.UseEsentModel(); // or UseMemoryModel()
                //}));

                //StripTessellationReps(model);
                //var mf = model.ModelFactors;

                // These names exist in many xBIM builds; if one doesn’t compile, remove it and keep the rest.
                //mf.Precision = Math.Max(mf.Precision, 5e-4);     // loosen if it’s extremely tight
                //mf.DeflectionTolerance = Math.Max(mf.DeflectionTolerance, 1e-3); // triangulation tolerance

                DumpNativeSearchInfo();

                //ForceCuttersToPenetrateHosts(model, cutDepthMeters: 0.6);
                //ForceCuttersToPenetrateHosts_SmartAxis(model, cutDepthMeters: 0.6);

                //OvercutOpenings(model, extraDepthMeters: 0.05, shiftStart: false);


                Console.WriteLine("Creating 3D geometry context (Tessellation)...");
                var context = new Xbim3DModelContext(model);
                context.CreateContext();

                Console.WriteLine("Building GLB + Metadata ID injection + Extracting IFC Metadata ...");
                var (gltfModel, metadataList) = BuildGlbWithFeatureIds(model, context, outFolder);

                Console.WriteLine($"Exporting GLB: {glbPath}");
                gltfModel.SaveGLB(glbPath);


                Console.WriteLine($"Exporting Metadaa: {metaPath}");
                var jsonOptions = new JsonSerializerOptions
                {
                    WriteIndented = true,
                    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
                };
                File.WriteAllText(metaPath, JsonSerializer.Serialize(metadataList, jsonOptions));

                Console.WriteLine();
                Console.WriteLine("GLB exported, validating EXT_mesh_features...");
                if (!ValidateExtMeshFeatures(glbPath))
                {
                    Console.WriteLine(" EXT_mesh_features validation FAILED. See warnings above.");
                }
                else
                {
                    Console.WriteLine(" EXT_mesh_features validation PASSED.");
                }
                Console.WriteLine();

                Console.WriteLine("IFC -> GLB Operation complete");

                return 0;
            }
            catch (Exception ex)
            {
                Console.WriteLine();
                Console.WriteLine("Error during Conversion Process: ");
                Console.WriteLine();
                PrintException(ex);
                Console.WriteLine();
                Console.WriteLine(ex.ToString());

                Console.WriteLine();
                Console.WriteLine("Press any key to exit...");
                Console.ReadKey();

                return -1;
            }
        }

        static void PrintUsage()
        {
            Console.WriteLine();
            Console.WriteLine("Usage:");
            Console.WriteLine("  IfcToGLBDemo <input.ifc> <outputFolder>");
            Console.WriteLine();
            Console.WriteLine("You can also just press Enter and enter paths interactively.");
            Console.WriteLine();
            Console.WriteLine("Enter 'exit' to stop application");
            Console.WriteLine();

        }

        static void PrintException(Exception ex, int indent = 0)
        {
            var pad = new string(' ', indent * 2);
            Console.WriteLine($"{pad}{ex.GetType().FullName}: {ex.Message}");

            if (ex is ReflectionTypeLoadException rtle && rtle.LoaderExceptions != null)
            {
                foreach (var le in rtle.LoaderExceptions)
                {
                    Console.WriteLine($"{pad}  LoaderException: {le.GetType().FullName}: {le.Message}");
                }
            }

            if (ex.InnerException != null)
            {
                Console.WriteLine($"{pad}Inner:");
                PrintException(ex.InnerException, indent + 1);
            }

            if (!string.IsNullOrWhiteSpace(ex.StackTrace))
            {
                Console.WriteLine($"{pad}StackTrace:");
                Console.WriteLine(ex.StackTrace);
            }
        }
        private static (ModelRoot Model, List<FeatureMeta> Metadata) BuildGlbWithFeatureIds(IfcStore _model, Xbim3DModelContext _context, string _outFolder)
        {

            //DEBUGGIN
            bool debugExportStyleGroups = false; // toggle
            bool debugExportShapeInstance = false;
            string debugStyleDir = Path.Combine(_outFolder, "DBG_STYLE"); // pass outFolder in, or hardcode temp
            Directory.CreateDirectory(debugStyleDir);
            //DEBUGGIN




            Tiles3DExtensions.RegisterExtensions();

            var voidedHosts = BuildVoidedHostSet(_model);

            var modelRoot = ModelRoot.CreateModel();
            //modelRoot.UseExtension("EXT_mesh_features");
            //modelRoot.ExtensionsUsed.Add(EXTMeshFeaturesPrimitive.EXTENSION_NAME);
            var rootstructuralmetadata = modelRoot.UseStructuralMetadata();
            var schema = rootstructuralmetadata.UseEmbeddedSchema("ifc_schema");
            var schemaclass = schema.UseClassMetadata("ifcFeature");
            var dummyProp = schemaclass
                .UseProperty("dummy")
                .WithUInt8Type();


            var mesh = modelRoot.CreateMesh("IfcMesh");

            var materialCache = new Dictionary<(byte r, byte g, byte b, byte a), Material>();

            var metadataList = new List<FeatureMeta>();
            int featureIdCounter = 1;

            var products = _model.Instances.OfType<IIfcProduct>()
                .Where(p => _context.ShapeInstancesOf(p).Any())
                .Where(p => p is not IIfcSpace);
            //.Where(p => p is not IIfcOpeningElement)
            //.Where(p => p is not IIfcVoidingFeature);

            //string targetGlobalId = "0IUrb2HMzB$vQgKkoaZA1c";
            //var products = _model.Instances
            //    .OfType<IIfcProduct>()
            //    .Where(p => p.GlobalId == targetGlobalId);

            int globalFeatureCount = products.Count() + 1;
            var propertytable = schemaclass.AddPropertyTable(globalFeatureCount);

            var zeros = new byte[globalFeatureCount]; // defaults to 0
            propertytable
                .UseProperty(dummyProp)
                .SetValues(zeros);


            //var products = _model.Instances.OfType<IIfcProduct>()
            //    .Where(p => _context.ShapeInstancesOf(p).Any())
            //    .Where(p => p is not IIfcSpace)
            //    .Where(p => p is not IIfcOpeningElement)
            //    .Where(p => p is not IIfcVoidingFeature);

            Console.WriteLine($"Products with geometry: {products.Count()}");

            using var geomStore = _model.GeometryStore;
            using var reader = geomStore.BeginRead();
            float scale = GetLengthScaleToMeters(_model); //need to check the scale ifc is made with (current assumption mm)

            //var openingMap = BuildOpeningAabbMap(_model, _context, reader, scale, padMeters: 0.01f);

            foreach (var product in products)
            {
                if (product is IIfcOpeningElement) continue;
                if (product is IIfcVoidingFeature) continue;

                int featureId = featureIdCounter++;

                //bool isHostToCut =
                //    product is IIfcWall ||
                //    product is IIfcWallStandardCase ||
                //    product is IIfcSlab ||
                //    product is IIfcCurtainWall ||
                //    product is IIfcRoof ||
                //    product is IIfcPlate;


                //openingMap.TryGetValue(product.EntityLabel, out var openingAabbs);

                var meta = ExtractMetadataForProduct(product, featureId);
                metadataList.Add(meta);

                //var fallbackColor = GetColorFromIfcProduct(product);

                var fallbackColor = (product is IIfcOpeningElement)
                    ? new Vector4(1, 0, 0, 1) // bright red
                    : GetColorFromIfcProduct(product);
                Console.WriteLine($"Feature {featureId}: rgba=({fallbackColor.X:0.###},{fallbackColor.Y:0.###},{fallbackColor.Z:0.###},{fallbackColor.W:0.###})  name='{product.Name}' type={product.ExpressType?.Name}");



                var groups = new Dictionary<int, PrimitiveGroup>();

                var skippedDegenerateTrianglesPerproduct = 0;

                Console.WriteLine($"Product {featureId} '{product.Name}': styleLabels = {string.Join(",", _context.ShapeInstancesOf(product).Select(s => s.StyleLabel).Distinct())}");


                //Testing new skipping extra shape instance for products that goes through boolean subtraction process
                bool isVoidedHost = voidedHosts.Contains(product.EntityLabel);

                // 1) Collect instances + geom + triCount
                var rawInstances = _context.ShapeInstancesOf(product).ToList();

                var insts = new List<(dynamic si, IXbimShapeGeometryData geom, int tris)>(rawInstances.Count);

                foreach (var si in rawInstances)
                {
                    var g = reader.ShapeGeometryOfInstance(si) as IXbimShapeGeometryData;
                    if (g == null || g.ShapeData == null || g.ShapeData.Length == 0) continue;

                    int tris = GetTriangleCountFromShapeData(g.ShapeData);
                    insts.Add((si, g, tris));
                }

                // 2) Apply your test rule: for cut hosts with >1 instances, drop ONE smallest-tris instance
                if (isVoidedHost && insts.Count > 1)
                {
                    int minTris = insts.Min(x => x.tris);

                    bool dropped = false;
                    var kept = new List<(dynamic si, IXbimShapeGeometryData geom, int tris)>(insts.Count - 1);

                    foreach (var x in insts)
                    {
                        if (!dropped && x.tris == minTris)
                        {
                            dropped = true;
                            Console.WriteLine($"[CUT HOST DROP-MIN] #{product.EntityLabel} '{product.Name}' drop instanceLabel={x.si.InstanceLabel} style={x.si.StyleLabel} tris={x.tris}");
                            continue;
                        }
                        kept.Add(x);
                    }

                    insts = kept;
                }
                //END of test

                if (insts.Count > 1)
                {
                    Console.WriteLine($"[SHAPEINST] Product #{product.EntityLabel} '{product.Name}' Type={product.ExpressType?.Name} Instances={insts.Count}");
                    foreach (var x in insts)
                    {
                        Console.WriteLine($"    siLabel={x.si.InstanceLabel} style={x.si.StyleLabel} tris={x.tris}");
                    }
                }

                //foreach (var shapeInstace in _context.ShapeInstancesOf(product))
                foreach (var (shapeInstace, shapeGeom, triCount) in insts)
                {
                    int styleLabel = shapeInstace.StyleLabel;
                    if (styleLabel != 0)
                    {
                        DebugPrintStyleFromModel(_model, styleLabel);
                        //DebugPrintStyle(reader, styleLabel);
                        //break; // only do one per product to avoid spam
                    }
                    if (!groups.TryGetValue(styleLabel, out var group))
                    {
                        group = new PrimitiveGroup();

                        // styleLabel-based color, fallback to semantic traversal, then grey handled inside your fallback function
                        group.Rgba = GetColorFromStyleLabelOrFallback(_model, styleLabel, fallbackColor);

                        groups.Add(styleLabel, group);
                    }

                    //var shapeGeom = reader.ShapeGeometryOfInstance(shapeInstace) as IXbimShapeGeometryData; //POSSIBLE ERROR //this is commented to test shapeGeom from skipping process of dirty shape instance from boolean subtraction

                    if (debugExportShapeInstance)
                    {
                        var dbgDir = Path.Combine(_outFolder, "DBG_SHAPEINST");
                        DebugExportShapeInstanceGlb(
                            dbgDir,
                            product.EntityLabel,
                            product.Name?.ToString(),
                            shapeInstace.StyleLabel,
                            shapeInstace.InstanceLabel,
                            shapeGeom,
                            shapeInstace.Transformation,
                            scale
                        );
                    }

                    if (shapeGeom == null || shapeGeom.ShapeData.Length == 0) continue;

                    XbimShapeTriangulation triangulation;
                    using (var ms = new MemoryStream(shapeGeom.ShapeData))
                    using(var br = new BinaryReader(ms))
                    {
                        triangulation = br.ReadShapeTriangulation();
                    }

                    triangulation.ToPointsWithNormalsAndIndices(
                        out List<float[]> posNorms,
                        out List<int> triIndices);

                    var xTransform = shapeInstace.Transformation;

                    int skippedDegenerateTrianglesPerInstance = 0;

                    for (int i = 0; i < triIndices.Count; i += 3)
                    {
                        int i0 = triIndices[i];
                        int i1 = triIndices[i + 1];
                        int i2 = triIndices[i + 2];

                        var v0 = posNorms[i0];
                        var v1 = posNorms[i1];
                        var v2 = posNorms[i2];

                        var p0 = TransformPosition(v0, xTransform, scale);
                        var p1 = TransformPosition(v1, xTransform, scale);
                        var p2 = TransformPosition(v2, xTransform, scale);

                        //fail safe for degenerated triangles (This calculation might be duplicated in ComputeNormal Function for mathematical fail safe)
                        //Possible impact performance but ensure correctness. OPTIONAL TO REMOVE
                        var u = p1 - p0;
                        var v = p2 - p0;
                        var cross = Vector3.Cross(u, v);

                        if (!float.IsFinite(cross.X) || !float.IsFinite(cross.Y) || !float.IsFinite(cross.Z))
                        {
                            skippedDegenerateTrianglesPerInstance++;
                            skippedDegenerateTrianglesPerproduct++;
                            continue;
                        }
                        var len2 = cross.LengthSquared();
                        if (len2 < 1e-20f)
                        {
                            skippedDegenerateTrianglesPerInstance++;
                            skippedDegenerateTrianglesPerproduct++;
                            continue;
                        }
                        //End fail safe

                        //void space subtraction
                        //if (isHostToCut && openingAabbs != null && openingAabbs.Count > 0)
                        //{

                        //    var triMin = Vector3.Min(p0, Vector3.Min(p1, p2));
                        //    var triMax = Vector3.Max(p0, Vector3.Max(p1, p2));
                        //    var triAabb = new Aabb(triMin, triMax);

                        //    bool drop = false;

                        //    for (int oi = 0; oi < openingAabbs.Count; oi++)
                        //    {
                        //        var open = openingAabbs[oi];

                        //        // Broad phase: if triangle doesn't even intersect the opening box, ignore it
                        //        if (!open.Intersects(triAabb))
                        //            continue;

                        //        // Narrow phase: only drop if triangle is mostly inside the opening
                        //        int inside = 0;
                        //        if (open.Contains(p0)) inside++;
                        //        if (open.Contains(p1)) inside++;
                        //        if (open.Contains(p2)) inside++;

                        //        // centroid check helps catch long thin tris
                        //        var centroid = (p0 + p1 + p2) / 3f;
                        //        bool centroidInside = open.Contains(centroid);

                        //        // RULE: drop only if it's convincingly inside
                        //        if (inside >= 2 || centroidInside)
                        //        {
                        //            drop = true;
                        //            break;
                        //        }
                        //    }

                        //    if (drop)
                        //    {
                        //        skippedDegenerateTrianglesPerInstance++;
                        //        skippedDegenerateTrianglesPerproduct++;
                        //        continue;
                        //    }

                        //}
                        // void space subtraction END


                        ////using flat normal per triangle face method
                        //var n = ComputeNormal(p0, p1, p2);
                        //var n0 = n;
                        //var n1 = n;
                        //var n2 = n;

                        //using xBIM normal method
                        var n0 = TransformNormal(v0, xTransform);
                        var n1 = TransformNormal(v1, xTransform);
                        var n2 = TransformNormal(v2, xTransform);


                        //back up
                        //position.Add(p0);
                        //position.Add(p1);
                        //position.Add(p2);

                        //normals.Add(n0);
                        //normals.Add(n1);
                        //normals.Add(n2);

                        //featureIds.Add(featureId);
                        //featureIds.Add(featureId);
                        //featureIds.Add(featureId);

                        //indicies.Add(localVertexBase + 0);
                        //indicies.Add(localVertexBase + 1);
                        //indicies.Add(localVertexBase + 2);

                        //localVertexBase += 3;

                        // Per group within 1 instance
                        group.Positions.Add(p0);
                        group.Positions.Add(p1);
                        group.Positions.Add(p2);

                        group.Normals.Add(n0);
                        group.Normals.Add(n1);
                        group.Normals.Add(n2);

                        group.FeatureIds.Add(featureId);
                        group.FeatureIds.Add(featureId);
                        group.FeatureIds.Add(featureId);

                        group.Indices.Add(group.LocalVertexBase + 0);
                        group.Indices.Add(group.LocalVertexBase + 1);
                        group.Indices.Add(group.LocalVertexBase + 2);

                        group.LocalVertexBase += 3;

                    }
                    //Console.WriteLine($"Skipped Degenerated Triangles per instance: {skippedDegenerateTrianglesPerInstance}");
                }

                //if (position.Count == 0) continue;
                if (groups.Count == 0) continue;


                //Console.WriteLine($"Skipped Degenerated Triangles per product: {skippedDegenerateTrianglesPerproduct}");
                Console.WriteLine();

                //Console.WriteLine($"Feature {featureId}: verts={position.Count}, normals={normals.Count}, ids={featureIds.Count}, idx={indicies.Count}");

                Console.WriteLine($"Product {featureId} '{product.Name}' groups:");
                foreach (var kvp in groups)
                {
                    int styleLabel = kvp.Key;
                    var group = kvp.Value;
                    Console.WriteLine($"  style={styleLabel} verts={group.Positions.Count} rgba=({group.Rgba.X:0.###},{group.Rgba.Y:0.###},{group.Rgba.Z:0.###},{group.Rgba.W:0.###})");
                    if (group.Positions.Count == 0) continue;

                    if (debugExportStyleGroups)
                    {
                        DebugExportSingleStyleGroupGlb(debugStyleDir, product.EntityLabel, product.Name?.ToString(), styleLabel, group);
                    }

                    var mat = GetOrCreateMaterial(modelRoot, materialCache, group.Rgba);

                    var primitive = mesh.CreatePrimitive();
                    primitive.DrawPrimitiveType = PrimitiveType.TRIANGLES;
                    primitive.Material = mat;

                    // Use unique accessor names (include styleLabel)
                    var posAccessor = CreateVec3Accessor(modelRoot, $"pos_{featureId}_s{styleLabel}", group.Positions);
                    primitive.SetVertexAccessor("POSITION", posAccessor);

                    var nrmAccessor = CreateVec3Accessor(modelRoot, $"nrm_{featureId}_s{styleLabel}", group.Normals);
                    primitive.SetVertexAccessor("NORMAL", nrmAccessor);

                    var featAccessor = CreateFeatureIdAccessor(modelRoot, $"fid_{featureId}_s{styleLabel}", group.FeatureIds);
                    primitive.SetVertexAccessor("_FEATURE_ID_0", featAccessor);

                    var featureInfo = new FeatureIDBuilder(globalFeatureCount, 0, propertytable);
                    //featureInfo.NullFeatureId = 0; //This is for declaration of null IDs.

                    primitive.AddMeshFeatureIds(featureInfo);

                    //AttachExtMeshFeatures(primitive, group.FeatureIds, label: "IfcProduct");

                    var idxAccessor = CreateIndexAccessor(modelRoot, $"idx_{featureId}_s{styleLabel}", group.Indices);
                    primitive.SetIndexAccessor(idxAccessor);
                }


//                var primitive = mesh.CreatePrimitive();

//                var posAccessor = CreateVec3Accessor(modelRoot, $"positions_{featureId}", position);
//                primitive.SetVertexAccessor("POSITION", posAccessor);


//                // NORMAL
//                var nrmAccessor = CreateVec3Accessor(modelRoot,$"normals_{featureId}", normals);
//                primitive.SetVertexAccessor("NORMAL", nrmAccessor);

//                // FEATURE_ID_0 (custom attribute, integer scalar)
//                var featAccessor = CreateFeatureIdAccessor(modelRoot, $"featureids_{featureId}", featureIds);
//                primitive.SetVertexAccessor("_FEATURE_ID_0", featAccessor);

//                // INDICES
//                var idxAccessor = CreateIndexAccessor(modelRoot, $"indices_{featureId}", indicies);
//                primitive.SetIndexAccessor(idxAccessor);



//                //var mb = new MaterialBuilder($"Mat_{featureId}")
//                //    .WithDoubleSide(true)
//                //    .WithAlpha(SharpGLTF.Materials.AlphaMode.OPAQUE);

//                //mb.WithChannelParam(KnownChannel.BaseColor, KnownProperty.RGBA, new Vector4(0.8f, 0.8f, 0.8f, 1.0f));
//                //mb.WithChannelParam(KnownChannel.MetallicRoughness, KnownProperty.MetallicFactor, 0.0f);
//                //mb.WithChannelParam(KnownChannel.MetallicRoughness, KnownProperty.RoughnessFactor, 1.0f);

//                //var mat = modelRoot.CreateMaterial(mb);
//                primitive.Material = mat;
//                primitive.DrawPrimitiveType = PrimitiveType.TRIANGLES;

            }
            // Create a single node referencing the mesh
            //modelRoot.CreateNode("Root").WithMesh(mesh);
            var scene = modelRoot.DefaultScene ?? modelRoot.UseScene("Scene");
            var node = scene.CreateNode("Root");
            node.Mesh = mesh;


            return (modelRoot, metadataList);

        }

        //Template code
        /// <summary>
        /// Extracts metadata for a product, including arbitrary IFC properties.
        /// GlobalId is not kept, as requested.
        /// </summary>
        /// 
        private static FeatureMeta ExtractMetadataForProduct(IIfcProduct product, int featureId)
        {
            var meta = new FeatureMeta
            {
                FeatureId = featureId,
                Name = product.Name?.ToString(),
                Type = product.ExpressType?.Name
            };

            var props = meta.Properties;

            // 1) Core info
            if (!string.IsNullOrEmpty(product.Description?.ToString()))
            {
                props["Description"] = product.Description.ToString();
            }

            // 2) Property sets via IsDefinedBy
            foreach (var rel in product.IsDefinedBy.OfType<IIfcRelDefinesByProperties>())
            {
                if (rel.RelatingPropertyDefinition is IIfcPropertySet pset)
                {
                    string psetName = pset.Name?.ToString() ?? "UnnamedPset";

                    foreach (var prop in pset.HasProperties)
                    {
                        if (prop is IIfcPropertySingleValue sv)
                        {
                            var propName = sv.Name.ToString();
                            var val = sv.NominalValue?.ToString();

                            if (!string.IsNullOrEmpty(propName) && val != null)
                            {
                                // Key format: "PsetName.PropertyName"
                                var key = $"{psetName}.{propName}";
                                props[key] = val;
                            }
                        }
                        // You can add handling for other property types if needed.
                    }
                }

                // Optionally handle IIfcElementQuantity here if you want quantities.
            }

            return meta;
        }
        //Template code

        //Inject MeshFeature Extension (OLD ATTEMPT)
        //private static void AttachExtMeshFeatures(MeshPrimitive primitive, IReadOnlyList<int> featureIds, string label = null)
        //{
        //    int maxId = 0;
        //    for (int i = 0; i < featureIds.Count; i++)
        //        if (featureIds[i] > maxId) maxId = featureIds[i];

        //    int featureCount = maxId + 1;

        //    var ext = new EXTMeshFeaturesPrimitive();
        //    ext.FeatureIds.Add(new EXTMeshFeaturesPrimitive.FeatureIdDef
        //    {
        //        Attribute = 0,              // points to _FEATURE_ID_0
        //        FeatureCount = featureCount,
        //        Label = label               // optional, can be null
        //    });

        //    primitive.SetExtension(ext);
        //}


        private static Vector3 TransformPosition(float[] _posNorm, XbimMatrix3D _m, float _scale)
        {
            var p = new XbimPoint3D(_posNorm[0], _posNorm[1], _posNorm[2]);

            var tp = _m.Transform(p);

            return new Vector3((float)(tp.X * _scale),(float)(tp.Y * _scale), (float)(tp.Z * _scale));
        }

        private static Vector3 TransformNormal(float[] _posNorm, XbimMatrix3D _m)
        {
            var n = new Vector3(_posNorm[3], _posNorm[4], _posNorm[5]);

            var nx = (float)(n.X * _m.M11 + n.Y * _m.M21 + n.Z * _m.M31);
            var ny = (float)(n.X * _m.M12 + n.Y * _m.M22 + n.Z * _m.M32);
            var nz = (float)(n.X * _m.M13 + n.Y * _m.M23 + n.Z * _m.M33);

            var nn = new Vector3(nx, ny, nz);

            if (!float.IsFinite(nn.X) || !float.IsFinite(nn.Y) || !float.IsFinite(nn.Z))
                return new Vector3(0, 0, 1);

            var len2 = nn.LengthSquared();
            if (len2 < 1e-20f)
                return new Vector3(0, 0, 1);

            return nn / MathF.Sqrt(len2);

            //if (nn.LengthSquared() > 0)
            //    nn = Vector3.Normalize(nn);

            //return nn;
        }

        private static Vector3 ComputeNormal(Vector3 _a, Vector3 _b, Vector3 _c)
        {
            var u = _b - _a;
            var v = _c - _a;
            var n = Vector3.Cross(u, v);

            //Math Fail safes (duplicated fail safe)
            if (!float.IsFinite(n.X) || !float.IsFinite(n.Y) || !float.IsFinite(n.Z))
                return new Vector3(0, 0, 1);

            var len2 = n.LengthSquared();

            if (len2 < 1e-20f)
                return new Vector3(0, 0, 1);

            if (len2 > 0)
                n = Vector3.Normalize(n);
            //END FAIL SAFE

            //if (n.LengthSquared() > 0)
            //    n = Vector3.Normalize(n);

            return n;
        }

        //private static Dictionary<int, List<Aabb>> BuildOpeningAabbMap(
        //    IfcStore model,
        //    Xbim3DModelContext context,
        //    IGeometryStoreReader reader,
        //    float scale,
        //    float padMeters = 0.01f) // 1cm padding helps avoid z-fighting misses
        //{
        //    var map = new Dictionary<int, List<Aabb>>();

        //    // IFC relation: Host element is voided by Opening element
        //    // Works for IFC2x3 and IFC4 via interfaces.
        //    var voidRels = model.Instances
        //        .OfType<IIfcRelVoidsElement>();

        //    foreach (var rel in voidRels)
        //    {
        //        var host = rel.RelatingBuildingElement as IIfcElement;
        //        var opening = rel.RelatedOpeningElement as IIfcOpeningElement;

        //        if (host == null || opening == null) continue;

        //        // Compute opening AABB in world space
        //        var aabb = ComputeElementWorldAabb(opening, context, reader, scale);

        //        // If no geometry, skip
        //        if (float.IsInfinity(aabb.Min.X)) continue;

        //        // Expand slightly so we reliably remove triangles along the opening boundary
        //        aabb = aabb.Expand(padMeters);

        //        int hostLabel = host.EntityLabel;

        //        if (!map.TryGetValue(hostLabel, out var list))
        //        {
        //            list = new List<Aabb>();
        //            map[hostLabel] = list;
        //        }

        //        list.Add(aabb);
        //    }

        //    return map;
        //}

        //private static Aabb ComputeElementWorldAabb(
        //    IIfcProduct element,
        //    Xbim3DModelContext context,
        //    IGeometryStoreReader reader,
        //    float scale)
        //{
        //    var aabb = Aabb.Empty();

        //    foreach (var shapeInstance in context.ShapeInstancesOf(element))
        //    {
        //        var shapeGeom = reader.ShapeGeometryOfInstance(shapeInstance) as IXbimShapeGeometryData;
        //        if (shapeGeom == null || shapeGeom.ShapeData == null || shapeGeom.ShapeData.Length == 0) continue;

        //        XbimShapeTriangulation triangulation;
        //        using (var ms = new MemoryStream(shapeGeom.ShapeData))
        //        using (var br = new BinaryReader(ms))
        //        {
        //            triangulation = br.ReadShapeTriangulation();
        //        }

        //        triangulation.ToPointsWithNormalsAndIndices(
        //            out List<float[]> posNorms,
        //            out List<int> triIndices);

        //        var xTransform = shapeInstance.Transformation;

        //        // We only need positions for AABB
        //        for (int i = 0; i < posNorms.Count; i++)
        //        {
        //            var p = TransformPosition(posNorms[i], xTransform, scale);
        //            aabb = aabb.Encapsulate(p);
        //        }
        //    }

        //    return aabb;
        //}


        private static Accessor CreateVec3Accessor(
            ModelRoot _model,
            string _name,
            IReadOnlyList<Vector3> _data)
        {
            var accessor = _model.CreateAccessor(_name);
            int count = _data.Count;
            if(count == 0) return accessor;

            var floatData = new float[count * 3];
            for(int i = 0; i < count; i++)
            {
                var v = _data[i];
                int o = i * 3;
                floatData[o + 0] = v.X;
                floatData[o + 1] = v.Y;
                floatData[o + 2] = v.Z;
            }

            var bytes = new Byte[floatData.Length * sizeof(float)];
            System.Buffer.BlockCopy(floatData, 0, bytes, 0, bytes.Length);

            int stride = 3 * sizeof(float);

            var bufferView = _model.UseBufferView(bytes, stride, BufferMode.ARRAY_BUFFER);

            var format = new AttributeFormat(DimensionType.VEC3, EncodingType.FLOAT, false);

            accessor.SetVertexData(bufferView, 0, count, format);

            return accessor;
        }

        private static Accessor CreateFeatureIdAccessor(
            ModelRoot model,
            string name,
            IReadOnlyList<int> featureIds)
        {
            var accessor = model.CreateAccessor(name);

            int count = featureIds.Count;
            if (count == 0) return accessor;

            // Cast to uint because EncodingType.UNSIGNED_INT is unsigned
            //var uintData = new uint[count];
            //var u16 = new ushort[count];
            var floatData = new float[count];
            for (int i = 0; i < count; i++)
            {
                //uintData[i] = (uint)featureIds[i];
                //int id = featureIds[i];
                //if (id < 0 || id > ushort.MaxValue)
                //    throw new InvalidOperationException($"FeatureId {id} out of range for UNSIGNED_SHORT (0..65535).");

                //u16[i] = (ushort)id;

                floatData[i] = (float)featureIds[i];
                //Console.WriteLine($"ID data: {floatData[i]}");

            }

            // uint[] -> byte[]
            //var length = (u16.Length % 2 > 0) ? u16.Length + 1 : u16.Length;
            var bytes = new byte[floatData.Length * sizeof(float)];
            //var bytes = new byte[length * sizeof(ushort)];

            System.Buffer.BlockCopy(floatData, 0, bytes, 0, bytes.Length);

            //int stride = sizeof(ushort); // 4 bytes per scalar

            //var bufferView = model.UseBufferView(bytes, stride, BufferMode.ARRAY_BUFFER);
            var bufferView = model.UseBufferView(bytes, 0, BufferMode.ARRAY_BUFFER);

            var format = new AttributeFormat(
                DimensionType.SCALAR,
                EncodingType.FLOAT,
                false);

            //Console.WriteLine();
            //Console.WriteLine($"Feature Accessor byte size: {format.ByteSize}");
            //Console.WriteLine();

            accessor.SetVertexData(bufferView, 0, count, format);

            return accessor;
        }

        private static Accessor CreateIndexAccessor(
            ModelRoot model,
            string name,
            IReadOnlyList<int> indices)
        {
            var accessor = model.CreateAccessor(name);

            int count = indices.Count;
            if (count == 0) return accessor;

            // Use unsigned int for safety (or ushort if you know count < 65535)
            var uintData = new uint[count];
            for (int i = 0; i < count; i++)
            {
                uintData[i] = (uint)indices[i];
            }

            var bytes = new byte[uintData.Length * sizeof(uint)];
            System.Buffer.BlockCopy(uintData, 0, bytes, 0, bytes.Length);

            //int stride = sizeof(uint); // 4 bytes per index

            //var bufferView = model.UseBufferView(bytes, stride, BufferMode.ELEMENT_ARRAY_BUFFER);
            var bufferView = model.UseBufferView(new ArraySegment<byte>(bytes), 0, BufferMode.ELEMENT_ARRAY_BUFFER);


            // Index accessor uses SetData / SetIndexData internally, but format is similar:
            //var format = new AttributeFormat(
            //    DimensionType.SCALAR,
            //    EncodingType.UNSIGNED_INT,
            //    false);

            //accessor.SetVertexData(bufferView, 0, count, format); // or accessor.SetIndexData(...) if available
            accessor.SetIndexData(bufferView, 0, count, IndexEncodingType.UNSIGNED_INT);
            return accessor;
        }


        /// <summary>
        /// Very simple IFC color extraction: tries to find a surface style color.
        /// Falls back to a default gray if none found.
        /// </summary>
        //private static Vector4 GetColorFromIfcProduct(IIfcProduct product)
        //{
        //    // Default light gray
        //    var defaultColor = new Vector4(0.8f, 0.8f, 0.8f, 1.0f);

        //    try
        //    {
        //        // This is intentionally simple and may need tuning depending on how your IFC is authored.

        //        // Many viewers use StyledByItem / SurfaceStyleRendering
        //        var styledItem = product.Representation?.Representations?
        //            .SelectMany(r => r.Items)
        //            .OfType<IIfcStyledItem>()
        //            .FirstOrDefault();

        //        if (styledItem != null)
        //        {
        //            foreach (var style in styledItem.Styles)
        //            {
        //                if (style is IIfcPresentationStyleAssignment psa)
        //                {
        //                    foreach (var pres in psa.Styles)
        //                    {
        //                        if (pres is IIfcSurfaceStyle surface)
        //                        {
        //                            var rendering = surface.Styles
        //                                .OfType<IIfcSurfaceStyleRendering>()
        //                                .FirstOrDefault();

        //                            if (rendering != null)
        //                            {
        //                                var col = rendering.SurfaceColour as IIfcColourRgb;
        //                                if (col != null)
        //                                {
        //                                    return new Vector4(
        //                                        (float)col.Red,
        //                                        (float)col.Green,
        //                                        (float)col.Blue,
        //                                        1.0f
        //                                    );
        //                                }
        //                            }
        //                        }
        //                    }
        //                }
        //            }
        //        }
        //    }
        //    catch
        //    {
        //        // If anything goes wrong, just fall back.
        //    }

        //    return defaultColor;
        //}


        private static Vector4 GetColorFromIfcProduct(IIfcProduct product)
        {
            // Default: light grey, opaque
            var fallback = new Vector4(0.8f, 0.8f, 0.8f, 1.0f);

            try
            {
                var rep = product.Representation;
                if (rep == null) return fallback;

                // Walk: Representation -> Items -> StyledByItem -> Styles
                foreach (var repr in rep.Representations)
                {
                    foreach (var item in repr.Items)
                    {
                        // In IFC4, RepresentationItem can have StyledByItem (0..*)
                        var styledItems = item.StyledByItem;
                        if (styledItems == null) continue;

                        foreach (var styled in styledItems)
                        {
                            foreach (var styleObj in styled.Styles)
                            {
                                // Often this is IfcPresentationStyleAssignment
                                if (styleObj is IIfcPresentationStyleAssignment psa)
                                {
                                    // PSA contains a list of presentation styles
                                    foreach (var ps in psa.Styles)
                                    {
                                        var c = TryGetRgbaFromStyleObject(ps);
                                        if (c.HasValue) return c.Value;
                                    }
                                }
                                else
                                {
                                    // Sometimes styles are directly surface styles
                                    var c = TryGetRgbaFromStyleObject(styleObj);
                                    if (c.HasValue) return c.Value;
                                }
                            }
                        }
                    }
                }
            }
            catch
            {
                // swallow and fallback
            }

            return fallback;
        }

        private static Vector4? TryGetRgbaFromStyleObject(object styleObj)
        {
            // Surface style is the common container
            if (styleObj is IIfcSurfaceStyle ss)
            {
                // ss.Styles contains shading/rendering variants
                foreach (var s in ss.Styles)
                {
                    // Rendering has transparency & richer params
                    if (s is IIfcSurfaceStyleRendering rendering)
                    {
                        var rgba = TryGetRgbaFromSurfaceStyleRendering(rendering);
                        if (rgba.HasValue) return rgba.Value;
                    }

                    // Shading usually has just surface colour
                    if (s is IIfcSurfaceStyleShading shading)
                    {
                        var rgba = TryGetRgbaFromSurfaceColour(shading.SurfaceColour, null);
                        if (rgba.HasValue) return rgba.Value;
                    }
                }
            }
            // Some IFCs put rendering/shading directly
            if (styleObj is IIfcSurfaceStyleRendering r2)
                return TryGetRgbaFromSurfaceStyleRendering(r2);

            if (styleObj is IIfcSurfaceStyleShading s2)
                return TryGetRgbaFromSurfaceColour(s2.SurfaceColour, null);

            return null;
        }

        private static Vector4? TryGetRgbaFromSurfaceStyleRendering(IIfcSurfaceStyleRendering rendering)
        {
            float alpha = 1.0f;

            try
            {
                var t = rendering.Transparency;
                if (t.HasValue)
                {
                    var tr = (float)t.Value;
                    tr = Math.Clamp(tr, 0.0f, 1.0f);
                    alpha = 1.0f - tr;
                }
            }
            catch { /* ignore */ }

            var rgba = TryGetRgbaFromSurfaceColour(rendering.SurfaceColour, alpha);

            if (rgba.HasValue) return rgba;

            try
            {
                var dc = rendering.DiffuseColour;
                if (dc is IIfcColourRgb rgb)
                    return new Vector4((float)rgb.Red, (float)rgb.Green, (float)rgb.Blue, alpha);
            }
            catch { /* ignore */ }

            return null;
        }

        private static Vector4? TryGetRgbaFromSurfaceColour(IIfcColourRgb rgb, float? alphaOverride)
        {
            if (rgb == null) return null;

            float a = alphaOverride ?? 1.0f;
            return new Vector4((float)rgb.Red, (float)rgb.Green, (float)rgb.Blue, a);
        }

        private static Material GetOrCreateMaterial(
            ModelRoot modelRoot,
            Dictionary<(byte r, byte g, byte b, byte a), Material> cache,
            Vector4 rgba)
        {
            // Clamp to [0,1]
            float r = Math.Clamp(rgba.X, 0f, 1f);
            float g = Math.Clamp(rgba.Y, 0f, 1f);
            float b = Math.Clamp(rgba.Z, 0f, 1f);
            float a = Math.Clamp(rgba.W, 0f, 1f);

            // Quantize for stable caching (avoid floating-point “almost equal” duplicates)
            static byte Q(float v) => (byte)Math.Clamp((int)MathF.Round(v * 255f), 0, 255);

            (byte r, byte g, byte b, byte a) key = (Q(r), Q(g), Q(b), Q(a));
            if (cache.TryGetValue(key, out var existing))
                return existing;

            // Build material
            var mb = new MaterialBuilder($"Mat_{key.r}_{key.g}_{key.b}_{key.a}")
                .WithDoubleSide(true);

            // If alpha < 1 => transparent material
            //if (key.a < 255)
            if (a < 0.999f)

            {
                // BLEND for glass-like transparency
                mb = mb.WithAlpha(SharpGLTF.Materials.AlphaMode.BLEND);

                // Optional: you can tune cutoff / sorting later; BLEND is enough for now.
            }
            else
            {
                mb = mb.WithAlpha(SharpGLTF.Materials.AlphaMode.OPAQUE);
            }

            var basesrgb = new Vector4(key.r / 255f, key.g / 255f, key.b / 255f, key.a / 255f);
            var linearcolor = SrgbToLinear(basesrgb);
            // BaseColor RGBA
            mb.WithChannelParam(
                KnownChannel.BaseColor,
                KnownProperty.RGBA,
                //new Vector4(key.r / 255f, key.g / 255f, key.b / 255f, key.a / 255f));
                linearcolor);

            // BIM-ish defaults: non-metallic, rough
            mb.WithChannelParam(KnownChannel.MetallicRoughness, KnownProperty.MetallicFactor, 0.0f);
            mb.WithChannelParam(KnownChannel.MetallicRoughness, KnownProperty.RoughnessFactor, 1.0f);

            // Convert builder -> Schema2 material
            var mat = modelRoot.CreateMaterial(mb);

            cache[key] = mat;
            return mat;
        }

        //GetStyle material 
        private static Vector4 GetColorFromStyleLabelOrFallback(IfcStore model, int styleLabel, Vector4 fallback)
        {
            if (styleLabel <= 0) return fallback;

            try
            {
                var inst = model.Instances[styleLabel];
                if (inst == null) return fallback;

                // Common case: IfcSurfaceStyle
                if (inst is IIfcSurfaceStyle ss)
                {
                    foreach (var s in ss.Styles)
                    {
                        if (s is IIfcSurfaceStyleRendering r)
                        {
                            float alpha = 1.0f;
                            if (r.Transparency.HasValue)
                            {
                                float tr = (float)r.Transparency.Value;
                                tr = Math.Clamp(tr, 0.0f, 1.0f);
                                alpha = 1.0f - tr;
                            }

                            if (r.SurfaceColour is IIfcColourRgb rgb)
                                return new Vector4((float)rgb.Red, (float)rgb.Green, (float)rgb.Blue, alpha);

                            if (r.DiffuseColour is IIfcColourRgb rgb2)
                                return new Vector4((float)rgb2.Red, (float)rgb2.Green, (float)rgb2.Blue, alpha);
                        }

                        if (s is IIfcSurfaceStyleShading sh && sh.SurfaceColour is IIfcColourRgb rgb3)
                        {
                            return new Vector4((float)rgb3.Red, (float)rgb3.Green, (float)rgb3.Blue, 1.0f);
                        }
                    }
                }

                // Sometimes styleLabel points directly to rendering/shading
                if (inst is IIfcSurfaceStyleRendering r2)
                {
                    float alpha = 1.0f;
                    if (r2.Transparency.HasValue)
                    {
                        float tr = (float)r2.Transparency.Value;
                        tr = Math.Clamp(tr, 0.0f, 1.0f);
                        alpha = 1.0f - tr;
                    }

                    if (r2.SurfaceColour is IIfcColourRgb rgb)
                        return new Vector4((float)rgb.Red, (float)rgb.Green, (float)rgb.Blue, alpha);

                    if (r2.DiffuseColour is IIfcColourRgb rgb2)
                        return new Vector4((float)rgb2.Red, (float)rgb2.Green, (float)rgb2.Blue, alpha);
                }

                if (inst is IIfcSurfaceStyleShading sh2 && sh2.SurfaceColour is IIfcColourRgb rgb4)
                    return new Vector4((float)rgb4.Red, (float)rgb4.Green, (float)rgb4.Blue, 1.0f);
            }
            catch
            {
                // ignore
                Console.WriteLine($"Something Weird Happened");
            }

            return fallback;
        }


        private static float GetLengthScaleToMeters(IfcStore _model)
        {
            // Default: assume metres
            float scale = 1.0f;

            try
            {
                var project = _model.Instances.FirstOrDefault<IIfcProject>();
                var units = project?.UnitsInContext?.Units;
                if (units == null) return scale;

                var lengthUnit = units
                    .OfType<IIfcSIUnit>()
                    .FirstOrDefault(u => u.UnitType == IfcUnitEnum.LENGTHUNIT);

                if (lengthUnit != null)
                {
                    if (lengthUnit.Name == IfcSIUnitName.METRE)
                    {
                        switch (lengthUnit.Prefix)
                        {
                            case IfcSIPrefix.MILLI:
                                scale = 0.001f;
                                break;
                            case IfcSIPrefix.CENTI:
                                scale = 0.01f;
                                break;
                            case null:
                                scale = 1.0f;
                                break;
                            default:
                                scale = 1.0f;
                                break;
                        }
                    }
                }
            }
            catch
            {

            }

            return scale;
        }

        //material debugging
        private static void DebugPrintStyle(dynamic reader, int styleLabel)
        {
            object? style = null;

            style = TryInvoke(reader, "StyleByLabel", styleLabel)
                ?? TryInvoke(reader, "GetStyle", styleLabel)
                ?? TryGetIndexer(reader, "Styles", styleLabel);

            if (style == null)
            {
                Console.WriteLine($"StyleLabel {styleLabel}: style not found on reader");
                return;
            }

            Console.WriteLine($"StyleLabel {styleLabel}: {style.GetType().FullName}");
            Console.WriteLine($"  {style}");
        }

        private static object? TryInvoke(dynamic obj, string methodName, int arg)
        {
            var t = ((object)obj).GetType();
            var m = t.GetMethod(methodName, new[] { typeof(int) });
            return m != null ? m.Invoke(obj, new object[] { arg }) : null;
        }

        private static object? TryGetIndexer(dynamic obj, string propName, int key)
        {
            var t = ((object)obj).GetType();
            var p = t.GetProperty(propName);
            var col = p?.GetValue(obj);
            if (col == null) return null;

            var idx = col.GetType().GetProperty("Item", new[] { typeof(int) });
            return idx != null ? idx.GetValue(col, new object[] { key }) : null;
        }

        //from model
        private static void DebugPrintStyleFromModel(IfcStore model, int styleLabel)
        {
            try
            {
                var inst = model.Instances[styleLabel]; // Express ID lookup
                if (inst == null)
                {
                    Console.WriteLine($"StyleLabel {styleLabel}: model.Instances[...] returned null");
                    return;
                }

                Console.WriteLine($"StyleLabel {styleLabel}: instType={inst.GetType().FullName}");

                var rgba = TryGetRgbaFromStyleObject(inst);
                if (rgba.HasValue)
                {
                    var c = rgba.Value;
                    Console.WriteLine($"  rgba=({c.X:0.###},{c.Y:0.###},{c.Z:0.###},{c.W:0.###})");
                }
                else
                {
                    Console.WriteLine("  TryGetRgbaFromStyleObject -> null (not a surface style / no rendering)");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"StyleLabel {styleLabel}: exception: {ex.Message}");
            }
        }

        //Color Correction
        private static float SrgbToLinear(float c)
        {
            c = Math.Clamp(c, 0f, 1f);
            return (c <= 0.04045f) ? (c / 12.92f)
                                   : MathF.Pow((c + 0.055f) / 1.055f, 2.4f);
        }

        private static Vector4 SrgbToLinear(Vector4 rgba)
        {
            return new Vector4(
                SrgbToLinear(rgba.X),
                SrgbToLinear(rgba.Y),
                SrgbToLinear(rgba.Z),
                Math.Clamp(rgba.W, 0f, 1f)
            );
        }

        //for checking
        static void PrintGltfAttributes(string glbPath)
        {
            Tiles3DExtensions.RegisterExtensions();
            var model = ModelRoot.Load(glbPath);

            Console.WriteLine($"Loaded: {glbPath}");
            Console.WriteLine($"Meshes: {model.LogicalMeshes.Count}");
            Console.WriteLine("extensionsUsed: " + string.Join(", ", model.ExtensionsUsed ?? Array.Empty<string>()));
            Console.WriteLine("extensionsRequired: " + string.Join(", ", model.ExtensionsRequired ?? Array.Empty<string>()));

            for (int mi = 0; mi < model.LogicalMeshes.Count; mi++)
            {
                var mesh = model.LogicalMeshes[mi];
                Console.WriteLine($"Mesh[{mi}] name='{mesh.Name}' primitives={mesh.Primitives.Count}");

                for (int pi = 0; pi < mesh.Primitives.Count; pi++)
                {
                    var prim = mesh.Primitives[pi];

                    var attrNames = prim.VertexAccessors.Keys.ToList();
                    Console.WriteLine($"  Prim[{pi}] attrs: {string.Join(", ", attrNames)}");

                    // Optional: if _FEATURE_ID_0 exists, print some sample values
                    if (prim.VertexAccessors.TryGetValue("_FEATURE_ID_0", out var featAcc))
                    {
                        Console.WriteLine($"    _FEATURE_ID_0: count={featAcc.Count} type={featAcc.Dimensions} comp={featAcc.Encoding}");

                        // Read first 10 values as floats (since you stored FLOAT)
                        // NOTE: API differs across SharpGLTF versions; this works in many builds:
                        var data = featAcc.AsScalarArray();
                        Console.WriteLine($"    first values: {string.Join(", ", data.Take(10))}");
                    }

                    var ext = prim.GetExtension<SharpGLTF.Schema2.Tiles3D.MeshExtMeshFeatures>();
                    if (ext == null)
                    {
                        Console.WriteLine($"Mesh[{mi}] Prim[{pi}] has NO EXT_mesh_features");
                        Console.WriteLine();
                        continue;
                    }
                    Console.WriteLine($"Mesh[{mi}] Prim[{pi}] EXT_mesh_features featureIds={ext.FeatureIds.Count}");
                    foreach (var fid in ext.FeatureIds)
                    {
                        Console.WriteLine($"  attribute={fid.Attribute} featureCount={fid.FeatureCount} nullFeatureId={fid.NullFeatureId} label={fid.Label}");
                    }
                    Console.WriteLine();
                }
            }
        }


        static bool ValidateExtMeshFeatures(string glbPath, bool checkValueRange = true, int maxExamplesPerIssue = 5)
        {
            Tiles3DExtensions.RegisterExtensions();

            var model = ModelRoot.Load(glbPath);

            int primTotal = 0;
            int primMissingExt = 0;
            int primMissingAttr = 0;
            int primBadAttrIndex = 0;
            int primFeatureCountTooSmall = 0;
            int primNegativeIds = 0;
            int primIdsOutOfRange = 0;

            // For concise output
            int printedMissingExt = 0;
            int printedMissingAttr = 0;
            int printedBadAttrIndex = 0;
            int printedFeatureCountTooSmall = 0;
            int printedNegative = 0;
            int printedOutOfRange = 0;

            bool anyProblem = false;

            // Quick global header checks (helpful)
            bool headerHasExtUsed = (model.ExtensionsUsed ?? Array.Empty<string>()).Contains("EXT_mesh_features");
            if (!headerHasExtUsed)
            {
                anyProblem = true;
                Console.WriteLine("[WARN] Model.extensionsUsed does NOT include EXT_mesh_features.");
            }

            for (int mi = 0; mi < model.LogicalMeshes.Count; mi++)
            {
                var mesh = model.LogicalMeshes[mi];

                for (int pi = 0; pi < mesh.Primitives.Count; pi++)
                {
                    primTotal++;
                    var prim = mesh.Primitives[pi];

                    // 1) Attribute exists?
                    bool hasFeatureAttr = prim.VertexAccessors.ContainsKey("_FEATURE_ID_0");
                    if (!hasFeatureAttr)
                    {
                        anyProblem = true;
                        primMissingAttr++;

                        if (printedMissingAttr < maxExamplesPerIssue)
                        {
                            Console.WriteLine($"[MISSING ATTR] Mesh[{mi}] Prim[{pi}] has no _FEATURE_ID_0 vertex attribute.");
                            printedMissingAttr++;
                        }

                        // If attribute is missing, no point checking further.
                        continue;
                    }

                    // 2) Extension exists?
                    var ext = prim.GetExtension<MeshExtMeshFeatures>();
                    if (ext == null)
                    {
                        anyProblem = true;
                        primMissingExt++;

                        if (printedMissingExt < maxExamplesPerIssue)
                        {
                            Console.WriteLine($"[MISSING EXT] Mesh[{mi}] Prim[{pi}] has _FEATURE_ID_0 but no EXT_mesh_features extension.");
                            printedMissingExt++;
                        }

                        // You may still want to continue to check values, but usually extension missing is the main issue.
                        continue;
                    }

                    // 3) Has at least one featureId entry?
                    if (ext.FeatureIds == null || ext.FeatureIds.Count == 0)
                    {
                        anyProblem = true;
                        primMissingExt++; // counts as "bad ext"
                        if (printedMissingExt < maxExamplesPerIssue)
                        {
                            Console.WriteLine($"[BAD EXT] Mesh[{mi}] Prim[{pi}] EXT_mesh_features exists but featureIds is empty.");
                            printedMissingExt++;
                        }
                        continue;
                    }

                    // 4) Validate the first (or all) FeatureIds entries.
                    // Most of your use-case: exactly 1 FeatureId set per primitive, attribute=0.
                    foreach (var fid in ext.FeatureIds)
                    {
                        // attribute index should be 0 if you use _FEATURE_ID_0
                        if (fid.Attribute.HasValue && fid.Attribute.Value != 0)
                        {
                            anyProblem = true;
                            primBadAttrIndex++;

                            if (printedBadAttrIndex < maxExamplesPerIssue)
                            {
                                Console.WriteLine($"[BAD ATTRIBUTE INDEX] Mesh[{mi}] Prim[{pi}] fid.Attribute={fid.Attribute} (expected 0 for _FEATURE_ID_0).");
                                printedBadAttrIndex++;
                            }
                        }

                        // 5) featureCount sanity: must be >= #distinct feature IDs (excluding nullFeatureId if present)
                        var acc = prim.GetVertexAccessor("_FEATURE_ID_0");
                        var values = acc.AsScalarArray(); // IEnumerable<float/double>
                        var distinct = values
                            .Select(v => (int)Math.Round(v))
                            .Distinct()
                            .ToList();

                        if (fid.NullFeatureId.HasValue)
                        {
                            distinct.Remove(fid.NullFeatureId.Value);
                        }

                        int distinctCount = distinct.Count;
                        if (fid.FeatureCount < distinctCount)
                        {
                            anyProblem = true;
                            primFeatureCountTooSmall++;

                            if (printedFeatureCountTooSmall < maxExamplesPerIssue)
                            {
                                Console.WriteLine($"[FEATURECOUNT TOO SMALL] Mesh[{mi}] Prim[{pi}] featureCount={fid.FeatureCount}, distinctIds(excl null)={distinctCount}.");
                                printedFeatureCountTooSmall++;
                            }
                        }

                        if (checkValueRange)
                        {
                            int minId = distinct.Count > 0 ? distinct.Min() : 0;
                            int maxId = distinct.Count > 0 ? distinct.Max() : 0;

                            if (minId < 0)
                            {
                                anyProblem = true;
                                primNegativeIds++;

                                if (printedNegative < maxExamplesPerIssue)
                                {
                                    Console.WriteLine($"[NEGATIVE IDS] Mesh[{mi}] Prim[{pi}] minId={minId}.");
                                    printedNegative++;
                                }
                            }

                            // If you intend propertyTable indexing later, IDs must be within [0, featureCount-1]
                            // (SharpGLTF’s validator enforces this range logic when it validates the extension content.)
                            if (maxId >= fid.FeatureCount)
                            {
                                anyProblem = true;
                                primIdsOutOfRange++;

                                if (printedOutOfRange < maxExamplesPerIssue)
                                {
                                    Console.WriteLine($"[IDS OUT OF RANGE] Mesh[{mi}] Prim[{pi}] maxId={maxId} but featureCount={fid.FeatureCount} (expected maxId <= featureCount-1).");
                                    printedOutOfRange++;
                                }
                            }
                        }
                    }
                }
            }

            Console.WriteLine();
            Console.WriteLine("==== EXT_mesh_features validation summary ====");
            Console.WriteLine($"Primitives total: {primTotal}");
            Console.WriteLine($"Missing _FEATURE_ID_0 attribute: {primMissingAttr}");
            Console.WriteLine($"Missing EXT_mesh_features extension: {primMissingExt}");
            Console.WriteLine($"Bad fid.Attribute index: {primBadAttrIndex}");
            Console.WriteLine($"featureCount too small: {primFeatureCountTooSmall}");
            if (checkValueRange)
            {
                Console.WriteLine($"Negative feature IDs: {primNegativeIds}");
                Console.WriteLine($"IDs out of [0, featureCount-1]: {primIdsOutOfRange}");
            }
            Console.WriteLine("Result: " + (anyProblem ? " Issues found" : " Looks good"));

            return !anyProblem;
        }



        static void DumpNativeSearchInfo()
        {
            Console.WriteLine("Process: " + (Environment.Is64BitProcess ? "x64" : "x86"));
            Console.WriteLine("BaseDir: " + AppContext.BaseDirectory);

            // Look for common native engine names (adjust if you know the exact filename in your packages)
            var candidates = new[]
            {
                "Xbim.Geometry.Engine64.dll",
                "XbimGeometryEngine64.dll",
                "engine64.dll",
                "xbimgeom64.dll"
            };

            foreach (var c in candidates)
            {
                var p = Path.Combine(AppContext.BaseDirectory, c);
                Console.WriteLine($"{c}: {(File.Exists(p) ? "FOUND" : "missing")}  ({p})");
            }
        }

        static void DumpProductReps(IIfcProduct product, string indent = "")
        {
            Console.WriteLine($"{indent}{product.ExpressType.Name} #{product.EntityLabel} Name='{product.Name}'");

            var rep = product.Representation;
            if (rep == null)
            {
                Console.WriteLine($"{indent}  No Representation");
                return;
            }

            foreach (var r in rep.Representations.OfType<IIfcShapeRepresentation>())
            {
                Console.WriteLine($"{indent}  RepId='{r.RepresentationIdentifier}', RepType='{r.RepresentationType}', Items={r.Items.Count}");
            }
        }

        static void DumpOpeningCutterInfo(IIfcFeatureElementSubtraction opening, string indent = "    ")
        {
            Console.WriteLine($"{indent}{opening.ExpressType.Name} #{opening.EntityLabel} Name='{opening.Name}'");

            var reps = opening.Representation?.Representations?.OfType<IIfcShapeRepresentation>()
                       ?? Enumerable.Empty<IIfcShapeRepresentation>();

            bool foundAny = false;

            foreach (var rep in reps)
            {
                foreach (var item in rep.Items)
                {
                    if (item is IIfcExtrudedAreaSolid ex)
                    {
                        foundAny = true;
                        Console.WriteLine($"{indent}  RepId='{rep.RepresentationIdentifier}' Type='{rep.RepresentationType}' Extruded Depth={ex.Depth}");
                    }
                    else if (item is IIfcBooleanClippingResult)
                    {
                        foundAny = true;
                        Console.WriteLine($"{indent}  RepId='{rep.RepresentationIdentifier}' Type='{rep.RepresentationType}' BooleanClippingResult");
                    }
                    else if (item is IIfcFacetedBrep || item is IIfcAdvancedBrep)
                    {
                        foundAny = true;
                        Console.WriteLine($"{indent}  RepId='{rep.RepresentationIdentifier}' Type='{rep.RepresentationType}' BRep={item.ExpressType.Name}");
                    }
                }
            }

            if (!foundAny)
            {
                Console.WriteLine($"{indent}  (No ExtrudedAreaSolid/Clipping/BRep found in opening rep items — could be mapped/tessellation/other)");
            }
        }

        static void DebugDumpWallsWithOpenings(IfcStore model, int takeWalls = 5)
        {
            // Get all void relationships
            var voidRels = model.Instances
                .OfType<IIfcRelVoidsElement>()
                .ToList();

            // Find walls that are hosts in RelVoidsElement
            var wallHosts = voidRels
                .Select(r => r.RelatingBuildingElement)
                .OfType<IIfcWall>()
                .Distinct()
                .Take(takeWalls)
                .ToList();

            Console.WriteLine($"\n[DEBUG] Walls with RelVoidsElement (showing {wallHosts.Count}):");

            foreach (var wall in wallHosts)
            {
                var openings = voidRels
                    .Where(r => ReferenceEquals(r.RelatingBuildingElement, wall))
                    .Select(r => r.RelatedOpeningElement) // this is IIfcFeatureElementSubtraction in IFC4
                    .ToList();

                Console.WriteLine($"\n[WALL] #{wall.EntityLabel} GlobalId={wall.GlobalId} Name='{wall.Name}' Openings={openings.Count}");

                DumpProductReps(wall, indent: "  ");
                DumpWallExtrusionDirectionWorld(wall, indent: "  ");


                foreach (var opening in openings)
                {
                    Console.WriteLine($"  OpeningElement runtime type: {opening.ExpressType.Name}");
                    DumpOpeningCutterInfo(opening, indent: "  ");
                    DumpOpeningExtrusionDirectionWorld(opening, indent: "  ");
                }
            }
        }


        static void DumpOpeningExtrusionDirectionWorld(IIfcFeatureElementSubtraction opening, string indent = "  ")
        {
            // Find first extruded solid in Body rep
            var reps = opening.Representation?.Representations?.OfType<IIfcShapeRepresentation>()
                       ?? Enumerable.Empty<IIfcShapeRepresentation>();

            foreach (var rep in reps)
            {
                foreach (var item in rep.Items)
                {
                    if (item is IIfcExtrudedAreaSolid ex)
                    {
                        var d = ex.ExtrudedDirection?.DirectionRatios;
                        if (d == null || d.Count < 3)
                        {
                            Console.WriteLine($"{indent}ExtrudedDirection missing/invalid");
                            return;
                        }

                        // Local direction
                        var localDir = new XbimVector3D((double)d[0], (double)d[1], (double)d[2]);
                        if (localDir.Length < 1e-6)
                        {
                            Console.WriteLine($"{indent}ExtrudedDirection is near zero");
                            return;
                        }
                        localDir = localDir.Normalized();

                        // Convert opening placement to a transform (object placement → world)
                        // xBIM provides this extension:
                        var m = opening.ObjectPlacement.ToMatrix3D();

                        // Transform direction by rotation part (ignore translation)
                        var worldDir = new XbimVector3D(
                            localDir.X * m.M11 + localDir.Y * m.M21 + localDir.Z * m.M31,
                            localDir.X * m.M12 + localDir.Y * m.M22 + localDir.Z * m.M32,
                            localDir.X * m.M13 + localDir.Y * m.M23 + localDir.Z * m.M33
                        ).Normalized();

                        Console.WriteLine($"{indent}Opening Extruded Depth={ex.Depth:0.###}");
                        Console.WriteLine($"{indent}Local ExtrudeDir=({localDir.X:0.###},{localDir.Y:0.###},{localDir.Z:0.###})");
                        Console.WriteLine($"{indent}World ExtrudeDir=({worldDir.X:0.###},{worldDir.Y:0.###},{worldDir.Z:0.###})");
                        return;
                    }
                }
            }

            Console.WriteLine($"{indent}(No IfcExtrudedAreaSolid found for direction)");
        }

        static void DumpWallExtrusionDirectionWorld(IIfcWall wall, string indent = "  ")
        {
            var reps = wall.Representation?.Representations?.OfType<IIfcShapeRepresentation>()
                       ?? Enumerable.Empty<IIfcShapeRepresentation>();

            foreach (var rep in reps)
            {
                foreach (var item in rep.Items)
                {
                    if (item is IIfcExtrudedAreaSolid ex)
                    {
                        var d = ex.ExtrudedDirection?.DirectionRatios;
                        if (d == null || d.Count < 3) return;

                        var localDir = new XbimVector3D((double)d[0], (double)d[1], (double)d[2]);
                        if (localDir.Length < 1e-6) return;
                        localDir = localDir.Normalized();

                        var m = wall.ObjectPlacement.ToMatrix3D();
                        var worldDir = new XbimVector3D(
                            localDir.X * m.M11 + localDir.Y * m.M21 + localDir.Z * m.M31,
                            localDir.X * m.M12 + localDir.Y * m.M22 + localDir.Z * m.M32,
                            localDir.X * m.M13 + localDir.Y * m.M23 + localDir.Z * m.M33
                        ).Normalized();

                        Console.WriteLine($"{indent}Wall ExtrudeDir World=({worldDir.X:0.###},{worldDir.Y:0.###},{worldDir.Z:0.###})");
                        return;
                    }
                }
            }
        }

        //testing


        static void DebugExportSingleStyleGroupGlb(
            string outDir,
            int productLabel,
            string productName,
            int styleLabel,
            PrimitiveGroup group)
        {
            if (group.Positions.Count == 0 || group.Indices.Count == 0) return;

            Tiles3DExtensions.RegisterExtensions();

            var gltf = ModelRoot.CreateModel();
            var scene = gltf.DefaultScene ?? gltf.UseScene("Scene");

            var mesh = gltf.CreateMesh($"P{productLabel}_S{styleLabel}");
            var prim = mesh.CreatePrimitive();
            prim.DrawPrimitiveType = PrimitiveType.TRIANGLES;

            prim.SetVertexAccessor("POSITION", CreateVec3Accessor(gltf, "POSITION", group.Positions));
            prim.SetVertexAccessor("NORMAL", CreateVec3Accessor(gltf, "NORMAL", group.Normals));
            prim.SetIndexAccessor(CreateIndexAccessor(gltf, "INDICES", group.Indices));

            // Very obvious material
            var mb = new MaterialBuilder("DbgMat").WithDoubleSide(true);
            prim.Material = gltf.CreateMaterial(mb);

            var node = scene.CreateNode("Root");
            node.Mesh = mesh;

            string safeName = string.IsNullOrWhiteSpace(productName) ? "noname" : string.Concat(productName.Where(c => !Path.GetInvalidFileNameChars().Contains(c)));
            if (safeName.Length > 40) safeName = safeName.Substring(0, 40);

            var file = $"DBG_P{productLabel}_S{styleLabel}_{safeName}.glb";
            var path = Path.Combine(outDir, file);

            gltf.SaveGLB(path);

            Console.WriteLine($"[DBG_STYLE] wrote {path}  verts={group.Positions.Count} tris={group.Indices.Count / 3}");
        }



        static void DebugExportShapeInstanceGlb(
            string outDir,
            int productLabel,
            string productName,
            int styleLabel,
            int instanceLabel,                 // shapeInstance.InstanceLabel
            IXbimShapeGeometryData shapeGeom,
            XbimMatrix3D xTransform,
            float scale)
        {
            if (shapeGeom == null || shapeGeom.ShapeData == null || shapeGeom.ShapeData.Length == 0) return;

            Directory.CreateDirectory(outDir);

            // Decode triangulation
            XbimShapeTriangulation triangulation;
            using (var ms = new MemoryStream(shapeGeom.ShapeData))
            using (var br = new BinaryReader(ms))
                triangulation = br.ReadShapeTriangulation();

            triangulation.ToPointsWithNormalsAndIndices(out List<float[]> posNorms, out List<int> triIndices);

            var gltf = ModelRoot.CreateModel();
            var scene = gltf.DefaultScene ?? gltf.UseScene("Scene");
            var mesh = gltf.CreateMesh($"P{productLabel}_SI{instanceLabel}_S{styleLabel}");

            var prim = mesh.CreatePrimitive();
            prim.DrawPrimitiveType = PrimitiveType.TRIANGLES;

            var positions = new List<Vector3>(triIndices.Count);
            var normals = new List<Vector3>(triIndices.Count);
            var indices = new List<int>(triIndices.Count);

            int vbase = 0;

            for (int i = 0; i < triIndices.Count; i += 3)
            {
                int i0 = triIndices[i];
                int i1 = triIndices[i + 1];
                int i2 = triIndices[i + 2];

                var v0 = posNorms[i0];
                var v1 = posNorms[i1];
                var v2 = posNorms[i2];

                var p0 = TransformPosition(v0, xTransform, scale);
                var p1 = TransformPosition(v1, xTransform, scale);
                var p2 = TransformPosition(v2, xTransform, scale);

                var n0 = TransformNormal(v0, xTransform);
                var n1 = TransformNormal(v1, xTransform);
                var n2 = TransformNormal(v2, xTransform);

                positions.Add(p0); positions.Add(p1); positions.Add(p2);
                normals.Add(n0); normals.Add(n1); normals.Add(n2);

                indices.Add(vbase + 0);
                indices.Add(vbase + 1);
                indices.Add(vbase + 2);
                vbase += 3;
            }

            prim.SetVertexAccessor("POSITION", CreateVec3Accessor(gltf, "POSITION", positions));
            prim.SetVertexAccessor("NORMAL", CreateVec3Accessor(gltf, "NORMAL", normals));
            prim.SetIndexAccessor(CreateIndexAccessor(gltf, "INDICES", indices));

            // Debug material (visible)
            var mb = new MaterialBuilder("DbgMat").WithDoubleSide(true);
            mb.WithChannelParam(KnownChannel.BaseColor, KnownProperty.RGBA, new Vector4(0.8f, 0.2f, 0.2f, 1.0f));
            prim.Material = gltf.CreateMaterial(mb);

            var node = scene.CreateNode("Root");
            node.Mesh = mesh;

            string safeName = string.IsNullOrWhiteSpace(productName)
                ? "noname"
                : string.Concat(productName.Where(c => !Path.GetInvalidFileNameChars().Contains(c)));
            if (safeName.Length > 40) safeName = safeName.Substring(0, 40);

            var triCount = indices.Count / 3;

            var file = $"DBG_SI_P{productLabel}_SI{instanceLabel}_S{styleLabel}_{safeName}_tris{triCount}.glb";
            var path = Path.Combine(outDir, file);

            gltf.SaveGLB(path);

            Console.WriteLine($"[DBG_SI] wrote {path}  tris={triCount}  style={styleLabel}  instanceLabel={instanceLabel}");
        }


        static HashSet<int> BuildVoidedHostSet(IfcStore model)
        {
            var set = new HashSet<int>();
            foreach (var rel in model.Instances.OfType<IIfcRelVoidsElement>())
            {
                if (rel.RelatingBuildingElement is IIfcElement host)
                    set.Add(host.EntityLabel);
            }
            return set;
        }

        static int GetTriangleCountFromShapeData(byte[] shapeData)
        {
            if (shapeData == null || shapeData.Length == 0) return 0;

            using var ms = new MemoryStream(shapeData);
            using var br = new BinaryReader(ms);

            var tri = br.ReadShapeTriangulation();
            tri.ToPointsWithNormalsAndIndices(out _, out List<int> idx);

            return idx.Count / 3;
        }


        static void DumpIfcProducts(string ifcPath)
        {
            if (!File.Exists(ifcPath))
            {
                Console.WriteLine($"IFC file not found: {ifcPath}");
                return;
            }

            Console.WriteLine($"Opening IFC: {ifcPath}");

            using var model = IfcStore.Open(ifcPath);

            Console.WriteLine("Listing IFC products:");
            Console.WriteLine("--------------------------------------------------");

            int count = 0;

            foreach (var p in model.Instances.OfType<Xbim.Ifc4.Interfaces.IIfcProduct>())
            {
                Console.WriteLine(
                    $"Product: #{p.EntityLabel} " +
                    $"GlobalId={p.GlobalId} " +
                    $"Type={p.ExpressType?.Name} " +
                    $"Name='{p.Name}'"
                );
                count++;
            }

            Console.WriteLine("--------------------------------------------------");
            Console.WriteLine($"Total products: {count}");
        }





        static void StripTessellationReps(IfcStore model)
        {
            using var txn = model.BeginTransaction("Strip Tessellation Reps");

            int removed = 0;

            foreach (var p in model.Instances.OfType<IIfcProduct>())
            {
                var r = p.Representation;
                if (r == null) continue;

                var reps = r.Representations
                    .OfType<IIfcShapeRepresentation>()
                    .Where(sr => string.Equals(sr.RepresentationType, "Tessellation", StringComparison.OrdinalIgnoreCase))
                    .ToList();

                foreach (var tr in reps)
                {
                    r.Representations.Remove(tr);
                    removed++;
                }
            }

            txn.Commit();
            Console.WriteLine($"Removed Tessellation reps: {removed}");
        }

        static void OvercutOpenings(IfcStore model, double extraDepthMeters = 0.05, bool shiftStart = true)
        {
            using var txn = model.BeginTransaction("Overcut opening solids (epsilon)");

            int changed = 0;

            foreach (var opening in model.Instances.OfType<IIfcOpeningElement>())
            {
                var reps = opening.Representation?.Representations?.OfType<IIfcShapeRepresentation>()
                           ?? Enumerable.Empty<IIfcShapeRepresentation>();

                foreach (var rep in reps)
                {
                    // Only touch Body-ish reps (optional)
                    if (!string.Equals(rep.RepresentationIdentifier, "Body", StringComparison.OrdinalIgnoreCase))
                        continue;

                    foreach (var item in rep.Items)
                    {
                        if (item is not IIfcExtrudedAreaSolid ex) continue;

                        // 1) Increase depth
                        ex.Depth = ex.Depth + extraDepthMeters;
                        changed++;

                        // 2) Shift start backward by half epsilon (optional but helps avoid leaving a thin cap)
                        if (shiftStart && ex.Position is IIfcAxis2Placement3D p && ex.ExtrudedDirection?.DirectionRatios?.Count >= 3)
                        {
                            var dx = (double)ex.ExtrudedDirection.DirectionRatios[0];
                            var dy = (double)ex.ExtrudedDirection.DirectionRatios[1];
                            var dz = (double)ex.ExtrudedDirection.DirectionRatios[2];

                            var len = Math.Sqrt(dx * dx + dy * dy + dz * dz);
                            if (len > 1e-9)
                            {
                                dx /= len; dy /= len; dz /= len;

                                // move the extrusion start opposite the direction by half the extra depth
                                var back = extraDepthMeters * 0.5;

                                var loc = p.Location;
                                p.Location.Coordinates[0] = loc.Coordinates[0] - back * dx;
                                p.Location.Coordinates[1] = loc.Coordinates[1] - back * dy;
                                p.Location.Coordinates[2] = loc.Coordinates[2] - back * dz;
                            }
                        }
                    }
                }
            }

            txn.Commit();
            Console.WriteLine($"[DEBUG] OvercutOpenings changed extrusions: {changed}");
        }

        static void ForceCuttersToPenetrateHosts(IfcStore model, double cutDepthMeters = 2.0)
        {
            using var txn = model.BeginTransaction("Force opening cutters to penetrate host thickness");

            int changed = 0;
            int skippedNoExtrusion = 0;

            var voidRels = model.Instances.OfType<IIfcRelVoidsElement>().ToList();

            foreach (var rel in voidRels)
            {
                var host = rel.RelatingBuildingElement as IIfcElement;
                var feature = rel.RelatedOpeningElement; // IIfcFeatureElementSubtraction

                if (host == null || feature == null) continue;

                // Compute a "penetration direction" in WORLD space based on host type:
                // - Walls: use local Y axis (thickness direction) in world
                // - Slabs/Roofs: use local Z axis (thickness direction) in world
                var hostM = host.ObjectPlacement.ToMatrix3D();

                XbimVector3D hostPenWorld;

                if (host is IIfcWall)
                {
                    // local Y axis in world = (M21, M22, M23) using your normal-transform convention
                    hostPenWorld = new XbimVector3D(hostM.M21, hostM.M22, hostM.M23);
                }
                else if (host is IIfcSlab || host is IIfcRoof)
                {
                    // local Z axis in world = (M31, M32, M33)
                    hostPenWorld = new XbimVector3D(hostM.M31, hostM.M32, hostM.M33);
                }
                else
                {
                    // If you want: handle other host types later
                    continue;
                }

                if (hostPenWorld.Length < 1e-9) continue;
                hostPenWorld = hostPenWorld.Normalized();

                // Convert WORLD direction to FEATURE(OPENING) LOCAL direction.
                // Use feature placement matrix rotation transpose (inverse rotation).
                var featM = feature.ObjectPlacement.ToMatrix3D();

                var localX = hostPenWorld.X * featM.M11 + hostPenWorld.Y * featM.M12 + hostPenWorld.Z * featM.M13;
                var localY = hostPenWorld.X * featM.M21 + hostPenWorld.Y * featM.M22 + hostPenWorld.Z * featM.M23;
                var localZ = hostPenWorld.X * featM.M31 + hostPenWorld.Y * featM.M32 + hostPenWorld.Z * featM.M33;

                var localDir = new XbimVector3D(localX, localY, localZ);
                if (localDir.Length < 1e-9) continue;
                localDir = localDir.Normalized();

                // Modify extruded solids in the opening/feature
                var reps = feature.Representation?.Representations?.OfType<IIfcShapeRepresentation>()
                           ?? Enumerable.Empty<IIfcShapeRepresentation>();

                bool anyExtrusion = false;

                foreach (var rep in reps)
                {
                    if (!string.Equals(rep.RepresentationIdentifier, "Body", StringComparison.OrdinalIgnoreCase))
                        continue;

                    foreach (var item in rep.Items)
                    {
                        if (item is not IIfcExtrudedAreaSolid ex) continue;

                        anyExtrusion = true;

                        // Must exist to edit; if null, we skip to avoid creating new entities
                        if (ex.ExtrudedDirection == null) continue;

                        var ratios = ex.ExtrudedDirection.DirectionRatios;

                        // Ensure exactly 3 ratios
                        if (ratios.Count >= 3)
                        {
                            ratios[0] = localDir.X;
                            ratios[1] = localDir.Y;
                            ratios[2] = localDir.Z;
                        }
                        else
                        {
                            ratios.Clear();
                            ratios.Add(localDir.X);
                            ratios.Add(localDir.Y);
                            ratios.Add(localDir.Z);
                        }

                        // Make cutter long enough to definitely pass through the host
                        ex.Depth = cutDepthMeters;

                        changed++;
                    }
                }

                if (!anyExtrusion) skippedNoExtrusion++;
            }

            txn.Commit();
            Console.WriteLine($"[DEBUG] ForceCuttersToPenetrateHosts changed extrusions: {changed}, skipped(no extrusion): {skippedNoExtrusion}");
        }


        static void ForceCuttersToPenetrateHosts_SmartAxis(IfcStore model, double cutDepthMeters = 0.6)
        {
            using var txn = model.BeginTransaction("Force opening cutters to penetrate host thickness (smart axis)");

            int changed = 0;
            int hostWalls = 0, hostSlabs = 0;

            var voidRels = model.Instances.OfType<IIfcRelVoidsElement>().ToList();

            foreach (var rel in voidRels)
            {
                var host = rel.RelatingBuildingElement as IIfcElement;
                var feature = rel.RelatedOpeningElement; // IIfcFeatureElementSubtraction
                if (host == null || feature == null) continue;

                XbimVector3D penWorld;

                var hostM = host.ObjectPlacement.ToMatrix3D();

                if (host is IIfcWall wall)
                {
                    hostWalls++;

                    // Determine wall axis (baseline) in world, if possible
                    var axisWorld = TryGetWallAxisWorldDir(wall);

                    var xWorld = HostWorldAxisX(hostM);
                    var yWorld = HostWorldAxisY(hostM);

                    if (axisWorld.HasValue)
                    {
                        // thickness axis should be most perpendicular to wall axis
                        var dx = AbsDot(axisWorld.Value, xWorld);
                        var dy = AbsDot(axisWorld.Value, yWorld);
                        penWorld = (dx < dy) ? xWorld : yWorld;
                    }
                    else
                    {
                        // fallback: try Y first (common)
                        penWorld = yWorld;
                    }
                }
                else if (host is IIfcSlab || host is IIfcRoof)
                {
                    hostSlabs++;
                    // thickness direction usually local Z
                    penWorld = HostWorldAxisZ(hostM);
                }
                else
                {
                    continue;
                }

                if (penWorld.Length < 1e-9) continue;

                // Convert penetration direction into FEATURE local
                var featM = feature.ObjectPlacement.ToMatrix3D();
                var penLocal = WorldToLocalDir(featM, penWorld);
                if (penLocal.Length < 1e-9) continue;

                // Apply to all extruded solids in Body reps
                var reps = feature.Representation?.Representations?.OfType<IIfcShapeRepresentation>()
                           ?? Enumerable.Empty<IIfcShapeRepresentation>();

                foreach (var rep in reps)
                {
                    if (!string.Equals(rep.RepresentationIdentifier, "Body", StringComparison.OrdinalIgnoreCase))
                        continue;

                    foreach (var item in rep.Items)
                    {
                        if (item is not IIfcExtrudedAreaSolid ex) continue;
                        if (ex.ExtrudedDirection == null) continue;

                        var ratios = ex.ExtrudedDirection.DirectionRatios;
                        if (ratios.Count >= 3)
                        {
                            ratios[0] = penLocal.X;
                            ratios[1] = penLocal.Y;
                            ratios[2] = penLocal.Z;
                        }
                        else
                        {
                            ratios.Clear();
                            ratios.Add(penLocal.X);
                            ratios.Add(penLocal.Y);
                            ratios.Add(penLocal.Z);
                        }

                        ex.Depth = cutDepthMeters;
                        changed++;
                    }
                }
            }

            txn.Commit();
            Console.WriteLine($"[DEBUG] SmartAxis changed extrusions: {changed} (hosts: walls={hostWalls}, slabs/roofs={hostSlabs})");
        }

        static XbimVector3D Normalize(XbimVector3D v)
        {
            var len = v.Length;
            if (len < 1e-12) return new XbimVector3D(0, 0, 0);
            return new XbimVector3D(v.X / len, v.Y / len, v.Z / len);
        }

        static double AbsDot(XbimVector3D a, XbimVector3D b)
        {
            return Math.Abs(a.X * b.X + a.Y * b.Y + a.Z * b.Z);
        }

        // Local X axis in world (based on your normal transform convention)
        static XbimVector3D HostWorldAxisX(XbimMatrix3D m) => Normalize(new XbimVector3D(m.M11, m.M12, m.M13));
        // Local Y axis in world
        static XbimVector3D HostWorldAxisY(XbimMatrix3D m) => Normalize(new XbimVector3D(m.M21, m.M22, m.M23));
        // Local Z axis in world
        static XbimVector3D HostWorldAxisZ(XbimMatrix3D m) => Normalize(new XbimVector3D(m.M31, m.M32, m.M33));

        static XbimVector3D? TryGetWallAxisWorldDir(IIfcWall wall)
        {
            var rep = wall.Representation;
            if (rep == null) return null;

            var axisRep = rep.Representations
                .OfType<IIfcShapeRepresentation>()
                .FirstOrDefault(r => string.Equals(r.RepresentationIdentifier, "Axis", StringComparison.OrdinalIgnoreCase));

            if (axisRep == null) return null;

            // Most common: IfcPolyline in Axis rep
            foreach (var item in axisRep.Items)
            {
                if (item is IIfcPolyline pl && pl.Points.Count >= 2)
                {
                    var p0 = pl.Points[0];
                    var p1 = pl.Points[1];

                    // Axis is 2D; map into (x,y,0) in wall local, then to world
                    var m = wall.ObjectPlacement.ToMatrix3D();

                    var w0 = m.Transform(new XbimPoint3D(p0.X, p0.Y, 0));
                    var w1 = m.Transform(new XbimPoint3D(p1.X, p1.Y, 0));

                    var dir = new XbimVector3D(w1.X - w0.X, w1.Y - w0.Y, w1.Z - w0.Z);
                    if (dir.Length < 1e-9) return null;
                    return dir.Normalized();
                }
            }

            return null;
        }

        static XbimVector3D WorldToLocalDir(XbimMatrix3D m, XbimVector3D worldDir)
        {
            // Convert world direction into local using transpose of rotation part
            var lx = worldDir.X * m.M11 + worldDir.Y * m.M21 + worldDir.Z * m.M31;
            var ly = worldDir.X * m.M12 + worldDir.Y * m.M22 + worldDir.Z * m.M32;
            var lz = worldDir.X * m.M13 + worldDir.Y * m.M23 + worldDir.Z * m.M33;
            return Normalize(new XbimVector3D(lx, ly, lz));
        }

    }
}