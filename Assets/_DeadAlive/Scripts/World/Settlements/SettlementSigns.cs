using UnityEngine;

namespace DeadAlive.World
{
    /// <summary>
    /// Greybox name signs at the points where roads enter a settlement (post + board + text facing arriving
    /// traffic). Purely visual and deterministic, built with the settlement on every peer.
    /// </summary>
    public static class SettlementSigns
    {
        private static Font _font;

        public static void Build(SettlementData s, WorldGenerator gen, Transform parent, Material post, Material board)
        {
            if (s.type == SettlementType.Remote || s.entrances == null) return;
            _font ??= Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            var center = new Vector2(s.center.x, s.center.z);
            for (int i = 0; i < s.entrances.Count; i++)
            {
                var e = s.entrances[i];
                var inward = (center - e).normalized;
                if (inward.sqrMagnitude < 0.01f) continue;
                var right = new Vector2(inward.y, -inward.x); // right-hand side for traffic driving in
                var p2 = e - inward * 6f + right * 7.5f;       // a little outside the entrance, beside the road
                float y = gen.HeightAt(p2.x, p2.y);
                if (y < gen.WaterLevelAt(p2.x, p2.y)) continue;
                float yaw = Mathf.Atan2(inward.x, inward.y) * Mathf.Rad2Deg;

                var root = new GameObject($"Sign_{s.name}_{i}");
                root.transform.SetParent(parent, true);
                root.transform.SetPositionAndRotation(new Vector3(p2.x, y, p2.y), Quaternion.Euler(0f, yaw, 0f));

                var pole = GameObject.CreatePrimitive(PrimitiveType.Cube);
                pole.name = "Post";
                pole.transform.SetParent(root.transform, false);
                pole.transform.localPosition = new Vector3(0f, 1.1f, 0.18f); // behind the board (board spans z 0.05..0.11)
                pole.transform.localScale = new Vector3(0.12f, 2.6f, 0.12f);
                if (post != null) pole.GetComponent<Renderer>().sharedMaterial = post;

                var plate = GameObject.CreatePrimitive(PrimitiveType.Cube);
                plate.name = "Board";
                plate.transform.SetParent(root.transform, false);
                plate.transform.localPosition = new Vector3(0f, 2.15f, 0.08f);
                float width = Mathf.Clamp(s.name.Length * 0.22f + 0.6f, 1.6f, 4.2f);
                plate.transform.localScale = new Vector3(width, 0.7f, 0.06f);
                var plateCol = plate.GetComponent<Collider>();
                if (Application.isPlaying) Object.Destroy(plateCol); else Object.DestroyImmediate(plateCol);
                if (board != null) plate.GetComponent<Renderer>().sharedMaterial = board;

                // Text on the side facing arriving traffic (TextMesh front faces -Z; drivers look along +Z/inward).
                var textGo = new GameObject("Text");
                textGo.transform.SetParent(root.transform, false);
                textGo.transform.localPosition = new Vector3(0f, 2.15f, 0.04f);
                var tm = textGo.AddComponent<TextMesh>();
                tm.font = _font;
                tm.text = s.name.ToUpperInvariant();
                tm.fontSize = 48;
                tm.characterSize = 0.045f;
                tm.anchor = TextAnchor.MiddleCenter;
                tm.alignment = TextAlignment.Center;
                tm.color = new Color(0.95f, 0.95f, 0.9f);
                textGo.GetComponent<MeshRenderer>().sharedMaterial = _font.material;
            }
        }
    }
}
