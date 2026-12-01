using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace IAFoot.EditorTools
{
    /// <summary>
    /// Habillage des bords du terrain créés par <see cref="ArenaGeometryTools"/>. Aucun collider : la physique ne change pas.
    /// Un maillage par coin suit la limite du terrain (côté de la cage, ligne de but, arc jusqu'au mur latéral) :
    /// une bordure basse, blanche côté terrain et orange à l'extérieur comme le bord de l'arène, et de l'herbe plus
    /// foncée hors jeu. La bordure descend en pente douce à ses deux extrémités, pour rejoindre le bord existant.
    /// </summary>
    static class ArenaBoundaryVisuals
    {
        const string SettingsFolder = "Assets/IAFoot/Settings";
        const string MeshesPath = SettingsFolder + "/ArenaBoundaryMeshes.asset";

        // Hauteur au-dessus de l'herbe, largeurs vers l'extérieur du terrain, longueur des pentes aux extrémités.
        const float KerbHeight = 0.11f, KerbWidth = 0.055f, RimHeight = 0.125f, RimWidth = 0.055f;
        const float RampLength = 0.28f;
        // Retrait par rapport au mur du fond (bord blanc de l'arène) et arrondi du coin extérieur de l'herbe hors jeu.
        const float BackInset = 0.14f, TurfCornerRadius = 0.2f;
        const int ArcSteps = 32, StraightSteps = 16;

        // Sous-maillages, dans l'ordre des matériaux.
        const int Kerb = 0, Rim = 1, OutOfPlay = 2;

        public static void Build(Transform boundary, List<(float lineX, float minZ, float maxZ, bool left)> goals,
            float minX, float maxX, float minZ, float maxZ, Vector3 center, float groundY, float cornerRadius)
        {
            Material[] materials =
            {
                VisualMaterial("ArenaKerb", new Color(0.93f, 0.94f, 0.97f), 0.2f),
                VisualMaterial("ArenaRim", new Color(0.93f, 0.50f, 0.17f), 0.2f),
                VisualMaterial("ArenaOutOfPlay", new Color(0.17f, 0.36f, 0.09f), 0f),
            };

            // Les maillages gardent leur identifiant d'une génération à l'autre : on remplit ceux qui existent déjà.
            var meshes = new Dictionary<string, Mesh>();
            foreach (Object asset in AssetDatabase.LoadAllAssetsAtPath(MeshesPath))
            {
                if (asset is Mesh existing)
                    meshes[existing.name] = existing;
            }

            foreach (var goal in goals)
            {
                foreach (bool north in new[] { false, true })
                {
                    float wallX = goal.left ? minX : maxX;
                    float goalZ = north ? goal.maxZ : goal.minZ;
                    float cornerZ = north ? maxZ : minZ;
                    MeshBuilder builder = BuildCorner(wallX, goal.lineX, goalZ, cornerZ, center, groundY, cornerRadius);

                    string name = $"Boundary_{(goal.left ? "Blue" : "Red")}_{(north ? "N" : "S")}";
                    if (!meshes.TryGetValue(name, out Mesh mesh))
                    {
                        mesh = new Mesh { name = name };
                        if (meshes.Count == 0)
                            AssetDatabase.CreateAsset(mesh, MeshesPath);
                        else
                            AssetDatabase.AddObjectToAsset(mesh, MeshesPath);
                        meshes[name] = mesh;
                    }
                    builder.Apply(mesh);
                    EditorUtility.SetDirty(mesh);

                    // L'arène du prefab est à l'origine : le maillage est déjà dans le repère de FieldBoundary.
                    var visual = new GameObject("Visual_" + name);
                    visual.transform.SetParent(boundary, false);
                    visual.AddComponent<MeshFilter>().sharedMesh = mesh;
                    visual.AddComponent<MeshRenderer>().sharedMaterials = materials;
                }
            }
            AssetDatabase.SaveAssets();
        }

        static MeshBuilder BuildCorner(float wallX, float lineX, float goalZ, float cornerZ, Vector3 center,
            float groundY, float radius)
        {
            float sx = Mathf.Sign(center.x - lineX), sz = Mathf.Sign(center.z - cornerZ);
            float backX = wallX + sx * BackInset;
            var path = new List<Vector2>();
            // Des points rapprochés dans la pente seulement : près du poteau, l'angle rentrant a besoin d'un segment
            // plus long que la largeur de la bordure, sinon elle se replie sur elle-même.
            for (int i = 0; i <= StraightSteps; i++)
                path.Add(new Vector2(backX + sx * RampLength * i / StraightSteps, goalZ));
            path.Add(new Vector2(lineX, goalZ));
            int arcStart = path.Count;
            for (int i = 0; i <= ArcSteps; i++)
            {
                float a = Mathf.PI * 0.5f * i / ArcSteps;
                path.Add(new Vector2(lineX + sx * radius * (1f - Mathf.Cos(a)), cornerZ + sz * radius * (1f - Mathf.Sin(a))));
            }
            var corner = new Vector2(lineX, cornerZ);
            var outside = new Vector2(wallX, cornerZ);

            var builder = new MeshBuilder(3);
            float[] ramp = Ramp(path);
            builder.Strip(Kerb, path, outside, 0f, KerbWidth, groundY, KerbHeight, ramp);
            builder.Strip(Rim, path, outside, KerbWidth, KerbWidth + RimWidth, groundY, RimHeight, ramp);

            // Herbe hors jeu, posée sur le terrain : zone entre l'arc et l'ancien coin, puis le reste (coin arrondi).
            float y = groundY + 0.004f;
            Vector3 At(Vector2 p) => new Vector3(p.x, y, p.y);
            for (int i = arcStart; i < path.Count - 1; i++)
                builder.Triangle(OutOfPlay, At(corner), At(path[i]), At(path[i + 1]), Vector3.up);
            var turf = new List<Vector2> { corner };
            var turfCenter = new Vector2(backX + sx * TurfCornerRadius, cornerZ + sz * TurfCornerRadius);
            for (int i = 0; i <= 12; i++)
            {
                float a = Mathf.PI * 0.5f * i / 12f;
                turf.Add(turfCenter - new Vector2(sx * Mathf.Sin(a), sz * Mathf.Cos(a)) * TurfCornerRadius);
            }
            turf.Add(new Vector2(backX, goalZ));
            Vector3 fan = At(new Vector2(lineX, goalZ));
            for (int i = 0; i < turf.Count - 1; i++)
                builder.Triangle(OutOfPlay, fan, At(turf[i]), At(turf[i + 1]), Vector3.up);
            return builder;
        }

        /// <summary>Part de la hauteur en chaque point : 0 aux extrémités, 1 au-delà de RampLength.</summary>
        static float[] Ramp(List<Vector2> path)
        {
            var distance = new float[path.Count];
            for (int i = 1; i < path.Count; i++)
                distance[i] = distance[i - 1] + Vector2.Distance(path[i - 1], path[i]);
            float total = distance[path.Count - 1];
            var ramp = new float[path.Count];
            for (int i = 0; i < path.Count; i++)
                ramp[i] = Mathf.SmoothStep(0f, 1f, Mathf.Min(distance[i], total - distance[i]) / RampLength);
            return ramp;
        }

        static Material VisualMaterial(string name, Color color, float smoothness)
        {
            string path = $"{SettingsFolder}/{name}.mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            bool create = !material;
            if (create)
                material = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = name };
            material.SetColor("_BaseColor", color);
            material.SetFloat("_Smoothness", smoothness);
            if (create)
                AssetDatabase.CreateAsset(material, path);
            else
                EditorUtility.SetDirty(material);
            return material;
        }

        /// <summary>Maillage à facettes plates, avec un sous-maillage par matériau.</summary>
        sealed class MeshBuilder
        {
            readonly List<Vector3> vertices = new List<Vector3>();
            readonly List<Vector3> normals = new List<Vector3>();
            readonly List<int>[] triangles;

            public MeshBuilder(int subMeshes)
            {
                triangles = new List<int>[subMeshes];
                for (int i = 0; i < subMeshes; i++)
                    triangles[i] = new List<int>();
            }

            /// <summary>Triangle visible du côté de `normal`, quel que soit l'ordre des sommets.</summary>
            public void Triangle(int sub, Vector3 a, Vector3 b, Vector3 c, Vector3 normal)
            {
                if (Vector3.Dot(Vector3.Cross(b - a, c - a), normal) < 0f)
                    (b, c) = (c, b);
                int first = vertices.Count;
                vertices.Add(a);
                vertices.Add(b);
                vertices.Add(c);
                for (int i = 0; i < 3; i++)
                {
                    normals.Add(normal);
                    triangles[sub].Add(first + i);
                }
            }

            public void Quad(int sub, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 normal)
            {
                Triangle(sub, a, b, c, normal);
                Triangle(sub, a, c, d, normal);
            }

            /// <summary>
            /// Bande pleine le long de `path`, entre les décalages `near` et `far` du côté du point `outside`,
            /// posée en `y0` et haute de `height` × `ramp`.
            /// </summary>
            public void Strip(int sub, List<Vector2> path, Vector2 outside, float near, float far, float y0, float height, float[] ramp)
            {
                int last = path.Count - 1;
                Vector2 first = (path[1] - path[0]).normalized;
                float sign = Vector2.Dot(outside - path[0], new Vector2(-first.y, first.x)) >= 0f ? 1f : -1f;
                var side = new Vector2[last];   // normale de chaque segment, vers l'extérieur du terrain
                for (int i = 0; i < last; i++)
                {
                    Vector2 d = (path[i + 1] - path[i]).normalized;
                    side[i] = new Vector2(-d.y, d.x) * sign;
                }

                // Décalage en onglet : les bandes de deux segments voisins se rejoignent exactement.
                Vector3 P(int i, float distance, float y)
                {
                    Vector2 a = side[Mathf.Max(i - 1, 0)], b = side[Mathf.Min(i, last - 1)];
                    Vector2 miter = (a + b).normalized;
                    Vector2 p = path[i] + miter * (distance / Mathf.Max(0.3f, Vector2.Dot(miter, b)));
                    return new Vector3(p.x, y, p.y);
                }

                for (int i = 0; i < last; i++)
                {
                    var outward = new Vector3(side[i].x, 0f, side[i].y);
                    float top0 = y0 + height * ramp[i], top1 = y0 + height * ramp[i + 1];
                    Quad(sub, P(i, near, y0), P(i + 1, near, y0), P(i + 1, near, top1), P(i, near, top0), -outward);
                    Quad(sub, P(i, far, y0), P(i + 1, far, y0), P(i + 1, far, top1), P(i, far, top0), outward);
                    Quad(sub, P(i, near, top0), P(i + 1, near, top1), P(i + 1, far, top1), P(i, far, top0), Vector3.up);
                }
            }

            public void Apply(Mesh mesh)
            {
                mesh.Clear();
                mesh.SetVertices(vertices);
                mesh.SetNormals(normals);
                mesh.subMeshCount = triangles.Length;
                for (int i = 0; i < triangles.Length; i++)
                    mesh.SetTriangles(triangles[i], i);
                mesh.RecalculateBounds();
            }
        }
    }
}
