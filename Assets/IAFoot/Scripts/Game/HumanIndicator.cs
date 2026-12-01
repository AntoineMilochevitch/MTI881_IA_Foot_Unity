using System.Collections.Generic;
using UnityEngine;

namespace IAFoot.Game
{
    /// <summary>
    /// Repères du joueur humain, pour le reconnaître parmi ses coéquipiers : une pointe flottante au-dessus de la tête
    /// et une flèche au sol dans la direction du regard (celle du tir).
    /// </summary>
    public class HumanIndicator : MonoBehaviour
    {
        const float HeadHeight = 0.45f;
        const float BobAmplitude = 0.02f;

        Material material;
        Transform pointer;
        Mesh pointerMesh;
        Mesh arrowMesh;

        public void Configure(Material indicatorMaterial) => material = indicatorMaterial;

        // Start et non Awake : PlayerVisuals déplace en Awake les enfants déjà présents sous son modèle animé.
        void Start()
        {
            pointerMesh = BuildPointer(0.065f, 0.12f);
            pointer = CreatePart("Pointer", pointerMesh);

            arrowMesh = BuildArrow();
            CreatePart("AimArrow", arrowMesh).localPosition = new Vector3(0f, 0.008f, 0f);
        }

        void Update()
        {
            pointer.localPosition = Vector3.up * (HeadHeight + Mathf.Sin(Time.time * 4f) * BobAmplitude);
            pointer.Rotate(0f, 120f * Time.deltaTime, 0f, Space.Self);
        }

        void OnDestroy()
        {
            Destroy(pointerMesh);
            Destroy(arrowMesh);
        }

        Transform CreatePart(string partName, Mesh mesh)
        {
            var part = new GameObject(partName);
            part.transform.SetParent(transform, false);
            part.AddComponent<MeshFilter>().sharedMesh = mesh;
            var partRenderer = part.AddComponent<MeshRenderer>();
            partRenderer.sharedMaterial = material;
            partRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            partRenderer.receiveShadows = false;
            return part.transform;
        }

        /// <summary>Pyramide à 4 faces, pointe vers le bas.</summary>
        static Mesh BuildPointer(float halfWidth, float height)
        {
            Vector3 tip = Vector3.zero;
            Vector3[] top =
            {
                new Vector3(-halfWidth, height, -halfWidth), new Vector3(halfWidth, height, -halfWidth),
                new Vector3(halfWidth, height, halfWidth), new Vector3(-halfWidth, height, halfWidth),
            };
            var vertices = new List<Vector3>();
            for (int i = 0; i < 4; i++)
                vertices.AddRange(new[] { tip, top[i], top[(i + 1) % 4] });
            vertices.AddRange(new[] { top[0], top[2], top[1], top[0], top[3], top[2] });
            return BuildMesh("Pointer", vertices);
        }

        /// <summary>Flèche plate devant le joueur (+Z = regard).</summary>
        static Mesh BuildArrow() => BuildMesh("AimArrow", new List<Vector3>
        {
            new Vector3(-0.08f, 0f, 0.18f), new Vector3(0f, 0f, 0.33f), new Vector3(0.08f, 0f, 0.18f),
        });

        static Mesh BuildMesh(string meshName, List<Vector3> vertices)
        {
            var triangles = new int[vertices.Count];
            for (int i = 0; i < triangles.Length; i++)
                triangles[i] = i;
            var mesh = new Mesh { name = meshName };
            mesh.SetVertices(vertices);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
