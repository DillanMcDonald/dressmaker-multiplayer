using Framework;

namespace DressmakerVersus
{
    /// <summary>A dress in the game's own save format (as its dress export writes it), as one compact string.</summary>
    internal static class DressJson
    {
        public static string Write(DressState state)
        {
            var s = new JSONSerializer();
            s.BeginSerialization(new JSONSerializer.Config { SerializeObjectReferences = false });
            var json = (JSONObject)s.Serialize(state);
            s.EndSerialization();
            return json.GetJSONString(withWhitespace: false);
        }

        public static DressState Read(string json)
        {
            var d = new JSONDeserializer();
            d.BeginDeserialization();
            var state = d.Deserialize<DressState>(new JSONObject(json));
            d.EndDeserialization();
            return state;
        }
    }
}
