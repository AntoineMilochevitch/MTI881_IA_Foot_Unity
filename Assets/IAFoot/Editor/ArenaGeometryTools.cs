using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace IAFoot.EditorTools
{
    /// <summary>
    /// Bords du terrain anti-blocage, appliqués au prefab de l'arène (scène d'entraînement, copies parallèles et
    /// scènes de jeu en héritent) :
    /// - barrières pleines derrière la ligne de but, de chaque côté des cages : on ne peut plus passer derrière un but,
    ///   le seul espace au-delà de la ligne est l'intérieur des cages ;
    /// - coins arrondis (quart de cercle) entre ces barrières et les murs latéraux ;
    /// - matériau physique sans frottement sur tous les murs (le rebond à toute vitesse est géré par SoccerBall).
    /// Collision sur toute la hauteur des murs ; un rebord bas visible montre la limite du terrain.
    /// </summary>
    public static class ArenaGeometryTools
    {
        const string ArenaPrefab = "Assets/IAFoot/Prefabs/Arena.prefab";
        const string SettingsFolder = "Assets/IAFoot/Settings";
        const string WallMaterialPath = SettingsFolder + "/ArenaWall.asset";
        const string BoardMaterialPath = SettingsFolder + "/ArenaBoard.mat";
        const string RootName = "FieldBoundary";

        const float CornerRadius = 0.45f;
        const int CornerSegments = 12;
        const float SegmentThickness = 0.12f;
        const float BoardHeight = 0.22f;
        const float WallBounciness = 0.7f;

        [MenuItem("IA Foot/Arène/Coins arrondis et barrières derrière les buts (prefab)")]
        static void ApplyFromMenu()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                return;
            bool ok = ApplyToPrefab();
            EditorUtility.DisplayDialog("IA Foot", ok
                ? $"Bords du terrain mis à jour dans {ArenaPrefab}.\nPensez à recréer les scènes de jeu (IA Foot > Jouer contre l'IA)."
                : "Échec (voir la console).", "OK");
        }

        /// <summary>Ligne de commande : -executeMethod IAFoot.EditorTools.ArenaGeometryTools.ApplyAll (prefab + scènes de jeu).</summary>
        public static void ApplyAll()
        {
            bool ok = ApplyToPrefab();
            if (ok)
                PlaySceneBuilder.BuildAll();
            if (Application.isBatchMode && !ok)
                EditorApplication.Exit(1);
        }

        public static bool ApplyToPrefab()
        {
            PhysicsMaterial wallMaterial = WallMaterial();
            Material boardMaterial = BoardMaterial();
            GameObject root = PrefabUtility.LoadPrefabContents(ArenaPrefab);
            try
            {
                MatchManager match = root.GetComponent<MatchManager>();
                if (!match || !Build(match, wallMaterial, boardMaterial))
                    return false;
                PrefabUtility.SaveAsPrefabAsset(root, ArenaPrefab);
                Debug.Log($"[IA Foot] Bords du terrain enregistrés dans {ArenaPrefab}.");
                return true;
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        static bool Build(MatchManager match, PhysicsMaterial wallMaterial, Material boardMaterial)
        {
            Transform arena = match.transform;
            Transform walls = arena.Find("Walls");
            if (!walls)
            {
                Debug.LogError("[IA Foot] Pas d'objet 'Walls' dans l'arène.");
                return false;
            }

            // Intérieur du terrain, déduit des murs verticaux (comme les anciens coins en biseau).
            float minX = float.NegativeInfinity, maxX = float.PositiveInfinity;
            float minZ = float.NegativeInfinity, maxZ = float.PositiveInfinity;
            float bottom = float.PositiveInfinity, top = float.NegativeInfinity;
            Vector3 center = match.ballSpawn ? match.ballSpawn.position : arena.position;
            var vertical = new List<BoxCollider>();
            foreach (BoxCollider wall in walls.GetComponentsInChildren<BoxCollider>())
            {
                wall.sharedMaterial = wallMaterial;
                Bounds b = WorldBounds(wall);
                if (b.size.y < Mathf.Min(b.size.x, b.size.z) * 1.5f)
                    continue; // plafond
                vertical.Add(wall);
                bottom = Mathf.Min(bottom, b.min.y);
                top = Mathf.Max(top, b.max.y);
                if (b.size.x >= b.size.z)
                {
                    if (b.center.z > center.z) maxZ = Mathf.Min(maxZ, b.min.z);
                    else minZ = Mathf.Max(minZ, b.max.z);
                }
                else
                {
                    if (b.center.x > center.x) maxX = Mathf.Min(maxX, b.min.x);
                    else minX = Mathf.Max(minX, b.max.x);
                }
            }
            if (float.IsInfinity(minX) || float.IsInfinity(maxX) || float.IsInfinity(minZ) || float.IsInfinity(maxZ))
            {
                Debug.LogError("[IA Foot] Impossible de déduire les 4 bords du terrain à partir des murs.");
                return false;
            }
            Transform ceiling = null;
            foreach (BoxCollider wall in walls.GetComponentsInChildren<BoxCollider>())
                if (!vertical.Contains(wall))
                    ceiling = wall.transform;
            if (ceiling)
                top = Mathf.Min(top, WorldBounds(ceiling.GetComponent<BoxCollider>()).min.y);

            Collider ground = arena.Find("Ground") ? arena.Find("Ground").GetComponent<Collider>() : null;
            float groundY = ground ? WorldBounds(ground).max.y : center.y - 0.1f;
            bottom = Mathf.Min(bottom, groundY - 0.05f);

            // Cages : ligne de but (face avant des poteaux) et largeur extérieure du cadre.
            var goals = new List<(float lineX, float minZ, float maxZ, bool left)>();
            foreach (GoalZone zone in match.goals)
            {
                if (!zone)
                    continue;
                Transform frame = zone.transform.parent ? zone.transform.parent : zone.transform;
                Collider collider = frame.GetComponent<Collider>();
                Bounds b = collider ? WorldBounds(collider) : WorldBounds(zone.GetComponent<Collider>());
                bool left = b.center.x < center.x;
                goals.Add((left ? b.max.x : b.min.x, b.min.z, b.max.z, left));
                if (collider)
                    collider.sharedMaterial = wallMaterial;   // poteaux et barre : même rebond que les murs
            }
            if (goals.Count != 2)
            {
                Debug.LogError($"[IA Foot] {goals.Count} cage(s) trouvée(s) au lieu de 2.");
                return false;
            }

            Transform old = arena.Find("CornerDeflectors");
            if (old)
                Object.DestroyImmediate(old.gameObject);
            old = arena.Find(RootName);
            if (old)
                Object.DestroyImmediate(old.gameObject);
            Transform boundary = new GameObject(RootName).transform;
            boundary.SetParent(arena, false);

            float height = top - bottom;
            float midY = (top + bottom) * 0.5f;
            const float overlap = 0.06f;
            foreach (var goal in goals)
            {
                // Bloc plein entre le mur du fond et la ligne de but, de chaque côté de la cage.
                float wallX = goal.left ? minX - overlap : maxX + overlap;
                float x0 = Mathf.Min(wallX, goal.lineX), x1 = Mathf.Max(wallX, goal.lineX);
                foreach ((float z0, float z1, string side) in new[] { (minZ - overlap, goal.minZ, "S"), (goal.maxZ, maxZ + overlap, "N") })
                {
                    var c = new Vector3((x0 + x1) * 0.5f, midY, (z0 + z1) * 0.5f);
                    var size = new Vector3(x1 - x0, height, z1 - z0);
                    Block(boundary, $"GoalBarrier_{(goal.left ? "Blue" : "Red")}_{side}", c, Quaternion.identity, size,
                          wallMaterial, boardMaterial, groundY);
                }

                // Coins arrondis : entre la barrière (ligne de but) et chaque mur latéral.
                foreach (float cornerZ in new[] { minZ, maxZ })
                    RoundCorner(boundary, new Vector3(goal.lineX, 0f, cornerZ), center, bottom, top,
                                wallMaterial, boardMaterial, groundY);
            }

            Debug.Log($"[IA Foot] Terrain : x {goals.Find(g => g.left).lineX:F3} → {goals.Find(g => !g.left).lineX:F3} " +
                      $"(lignes de but), z {minZ:F3} → {maxZ:F3}, coins de rayon {CornerRadius}.");
            return true;
        }

        static void RoundCorner(Transform parent, Vector3 corner, Vector3 fieldCenter, float bottom, float top,
            PhysicsMaterial wallMaterial, Material boardMaterial, float groundY)
        {
            float sx = Mathf.Sign(fieldCenter.x - corner.x), sz = Mathf.Sign(fieldCenter.z - corner.z);
            // Centre de l'arc, à CornerRadius des deux bords ; l'arc va de la direction « vers la ligne de but »
            // à la direction « vers le mur latéral ».
            var arcCenter = new Vector3(corner.x + sx * CornerRadius, 0f, corner.z + sz * CornerRadius);
            float a0 = Mathf.Atan2(0f, -sx), a1 = Mathf.Atan2(-sz, 0f);
            if (Mathf.Abs(a1 - a0) > Mathf.PI)
                a1 += a1 < a0 ? 2f * Mathf.PI : -2f * Mathf.PI;
            float step = (a1 - a0) / CornerSegments;
            float length = 2f * CornerRadius * Mathf.Tan(Mathf.Abs(step) * 0.5f) + 0.02f;
            float height = top - bottom;
            for (int i = 0; i < CornerSegments; i++)
            {
                float a = a0 + step * (i + 0.5f);
                var outward = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                // Face intérieure du segment tangente à l'arc.
                Vector3 position = arcCenter + outward * (CornerRadius + SegmentThickness * 0.5f);
                position.y = (top + bottom) * 0.5f;
                Quaternion rotation = Quaternion.LookRotation(outward, Vector3.up);
                Block(parent, $"Corner_{(sx > 0 ? "W" : "E")}{(sz > 0 ? "S" : "N")}_{i:00}", position, rotation,
                      new Vector3(length, height, SegmentThickness), wallMaterial, boardMaterial, groundY);
            }
            // Le recoin derrière l'arc est fermé par les murs et la barrière : inaccessible.
        }

        /// <summary>Collider plein sur toute la hauteur + rebord bas visible.</summary>
        static void Block(Transform parent, string name, Vector3 position, Quaternion rotation, Vector3 size,
            PhysicsMaterial wallMaterial, Material boardMaterial, float groundY)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.SetPositionAndRotation(position, rotation);
            var box = go.AddComponent<BoxCollider>();
            box.size = size;
            box.sharedMaterial = wallMaterial;

            GameObject board = GameObject.CreatePrimitive(PrimitiveType.Cube);
            board.name = "Board";
            Object.DestroyImmediate(board.GetComponent<Collider>());
            board.transform.SetParent(go.transform, false);
            board.transform.localScale = new Vector3(size.x, BoardHeight, size.z);
            board.transform.position = new Vector3(position.x, groundY + BoardHeight * 0.5f, position.z);
            board.GetComponent<MeshRenderer>().sharedMaterial = boardMaterial;
        }

        static Bounds WorldBounds(Collider collider)
        {
            // Les bounds des colliders ne sont pas à jour dans une scène de prefab : on les recalcule.
            if (collider is BoxCollider box)
                return TransformBounds(collider.transform, new Bounds(box.center, box.size));
            if (collider is MeshCollider mesh && mesh.sharedMesh)
                return TransformBounds(collider.transform, mesh.sharedMesh.bounds);
            return collider.bounds;
        }

        static Bounds TransformBounds(Transform t, Bounds local)
        {
            var result = new Bounds(t.TransformPoint(local.center), Vector3.zero);
            for (int i = 0; i < 8; i++)
            {
                var corner = new Vector3(i & 1, (i >> 1) & 1, (i >> 2) & 1);
                result.Encapsulate(t.TransformPoint(local.min + Vector3.Scale(local.size, corner)));
            }
            return result;
        }

        static PhysicsMaterial WallMaterial()
        {
            var material = AssetDatabase.LoadAssetAtPath<PhysicsMaterial>(WallMaterialPath);
            bool create = !material;
            if (create)
                material = new PhysicsMaterial("ArenaWall");
            // Pas de frottement : le ballon glisse le long des murs au lieu de s'y arrêter.
            material.bounciness = WallBounciness;
            material.dynamicFriction = 0f;
            material.staticFriction = 0f;
            material.frictionCombine = PhysicsMaterialCombine.Minimum;
            material.bounceCombine = PhysicsMaterialCombine.Maximum;
            if (create)
                AssetDatabase.CreateAsset(material, WallMaterialPath);
            else
                EditorUtility.SetDirty(material);
            AssetDatabase.SaveAssets();
            return material;
        }

        static Material BoardMaterial()
        {
            var material = AssetDatabase.LoadAssetAtPath<Material>(BoardMaterialPath);
            if (material)
                return material;
            Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            material = new Material(shader) { name = "ArenaBoard" };
            material.SetColor("_BaseColor", new Color(0.92f, 0.93f, 0.96f));
            material.color = new Color(0.92f, 0.93f, 0.96f);
            AssetDatabase.CreateAsset(material, BoardMaterialPath);
            return material;
        }
    }
}
