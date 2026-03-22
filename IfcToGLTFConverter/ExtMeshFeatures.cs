using SharpGLTF.IO;
using SharpGLTF.Schema2;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace IfcToGLTFConverter
{
    public sealed class EXTMeshFeaturesPrimitive : JsonSerializable
    {
        public const string EXTENSION_NAME = "EXT_mesh_features";

        public List<FeatureIdDef> FeatureIds { get; } = new();

        protected override string GetSchemaName() => EXTENSION_NAME;

        protected override void SerializeProperties(Utf8JsonWriter writer)
        {
            // Writes:
            // "featureIds": [ { "attribute": 0, "featureCount": N, "label": "..." }, ... ]

            writer.WritePropertyName("featureIds");
            writer.WriteStartArray();

            foreach (var f in FeatureIds)
            {
                writer.WriteStartObject();

                writer.WriteNumber("featureCount", f.FeatureCount);

                // For vertex attribute _FEATURE_ID_0 -> attribute index is 0
                if (f.Attribute.HasValue) writer.WriteNumber("attribute", f.Attribute.Value);

                if (!string.IsNullOrWhiteSpace(f.Label)) writer.WriteString("label", f.Label);

                writer.WriteEndObject();
            }

            writer.WriteEndArray();
        }

        //Not needed at the moment, only needed for reading of glb file.
        protected override void DeserializeProperty(string jsonPropertyName, ref Utf8JsonReader reader)
        {
            reader.Skip();
        }

        public sealed class FeatureIdDef
        {
            public int FeatureCount { get; set; }
            public int? Attribute { get; set; } // 0 means _FEATURE_ID_0
            public string Label { get; set; }
        }
    }
}
