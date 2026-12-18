using System.Collections.Generic;
using UnityEngine;

namespace AgvTwin
{
    /// <summary>
    /// 不使用 GameObject.CreatePrimitive（会挂 Collider，WebGL 剔除 Physics 时会报错），
    /// 改为程序化生成无碰撞体的 Cube / Cylinder / Sphere / RoundedBox。
    /// </summary>
    public static class TwinPrimitives
    {
        private static Mesh cubeMesh;
        private static Mesh cylinderMesh;
        private static Mesh sphereMesh;
        private static Mesh roundedBoxMesh;

        public static GameObject CreateCube(
            Transform parent, string name, Vector3 localPosition, Vector3 localScale, Material material
        )
        {
            return CreateCube(parent, name, localPosition, localScale, material, Quaternion.identity);
        }

        public static GameObject CreateCube(
            Transform parent, string name, Vector3 localPosition, Vector3 localScale,
            Material material, Quaternion localRotation
        )
        {
            GameObject go = CreateMeshObject(parent, name, GetCubeMesh(), material);
            go.transform.localPosition = localPosition;
            go.transform.localRotation = localRotation;
            go.transform.localScale = localScale;
            return go;
        }

        public static GameObject CreateCylinder(
            Transform parent, string name, Vector3 localPosition, Vector3 localScale, Material material
        )
        {
            return CreateCylinder(parent, name, localPosition, localScale, material, Quaternion.identity);
        }

        public static GameObject CreateCylinder(
            Transform parent, string name, Vector3 localPosition, Vector3 localScale,
            Material material, Quaternion localRotation
        )
        {
            GameObject go = CreateMeshObject(parent, name, GetCylinderMesh(), material);
            go.transform.localPosition = localPosition;
            go.transform.localRotation = localRotation;
            go.transform.localScale = localScale;
            return go;
        }

        public static GameObject CreateSphere(
            Transform parent, string name, Vector3 localPosition, Vector3 localScale, Material material
        )
        {
            GameObject go = CreateMeshObject(parent, name, GetSphereMesh(), material);
            go.transform.localPosition = localPosition;
            go.transform.localScale = localScale;
            return go;
        }

        public static GameObject CreateRoundedBox(
            Transform parent, string name, Vector3 localPosition, Vector3 localScale, Material material
        )
        {
            GameObject go = CreateMeshObject(parent, name, GetRoundedBoxMesh(), material);
            go.transform.localPosition = localPosition;
            go.transform.localScale = localScale;
            return go;
        }

        private static GameObject CreateMeshObject(Transform parent, string name, Mesh mesh, Material material)
        {
            GameObject go = new GameObject(name);
            if (parent != null) go.transform.SetParent(parent, false);
            MeshFilter filter = go.AddComponent<MeshFilter>();
            filter.sharedMesh = mesh;
            MeshRenderer renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            renderer.receiveShadows = true;
            return go;
        }

        private static Mesh GetCubeMesh()
        {
            if (cubeMesh != null) return cubeMesh;
            List<Vector3> vertices = new List<Vector3>();
            List<Vector3> normals = new List<Vector3>();
            List<int> triangles = new List<int>();
            AddQuad(vertices, normals, triangles,
                new Vector3(-0.5f, -0.5f, -0.5f), new Vector3(0.5f, -0.5f, -0.5f),
                new Vector3(0.5f, 0.5f, -0.5f), new Vector3(-0.5f, 0.5f, -0.5f), Vector3.back);
            AddQuad(vertices, normals, triangles,
                new Vector3(-0.5f, -0.5f, 0.5f), new Vector3(0.5f, -0.5f, 0.5f),
                new Vector3(0.5f, 0.5f, 0.5f), new Vector3(-0.5f, 0.5f, 0.5f), Vector3.forward);
            AddQuad(vertices, normals, triangles,
                new Vector3(-0.5f, -0.5f, -0.5f), new Vector3(-0.5f, -0.5f, 0.5f),
                new Vector3(-0.5f, 0.5f, 0.5f), new Vector3(-0.5f, 0.5f, -0.5f), Vector3.left);
            AddQuad(vertices, normals, triangles,
                new Vector3(0.5f, -0.5f, -0.5f), new Vector3(0.5f, -0.5f, 0.5f),
                new Vector3(0.5f, 0.5f, 0.5f), new Vector3(0.5f, 0.5f, -0.5f), Vector3.right);
            AddQuad(vertices, normals, triangles,
                new Vector3(-0.5f, -0.5f, -0.5f), new Vector3(0.5f, -0.5f, -0.5f),
                new Vector3(0.5f, -0.5f, 0.5f), new Vector3(-0.5f, -0.5f, 0.5f), Vector3.down);
            AddQuad(vertices, normals, triangles,
                new Vector3(-0.5f, 0.5f, -0.5f), new Vector3(0.5f, 0.5f, -0.5f),
                new Vector3(0.5f, 0.5f, 0.5f), new Vector3(-0.5f, 0.5f, 0.5f), Vector3.up);

            Mesh mesh = new Mesh();
            mesh.name = "TwinCube";
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateBounds();
            cubeMesh = mesh;
            return cubeMesh;
        }

        private static void AddQuad(
            List<Vector3> vertices, List<Vector3> normals, List<int> triangles,
            Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 normal
        )
        {
            int front = vertices.Count;
            vertices.Add(a); vertices.Add(b); vertices.Add(c); vertices.Add(d);
            normals.Add(normal); normals.Add(normal); normals.Add(normal); normals.Add(normal);
            triangles.Add(front); triangles.Add(front + 1); triangles.Add(front + 2);
            triangles.Add(front); triangles.Add(front + 2); triangles.Add(front + 3);

            int back = vertices.Count;
            vertices.Add(a); vertices.Add(d); vertices.Add(c); vertices.Add(b);
            Vector3 opposite = -normal;
            normals.Add(opposite); normals.Add(opposite); normals.Add(opposite); normals.Add(opposite);
            triangles.Add(back); triangles.Add(back + 1); triangles.Add(back + 2);
            triangles.Add(back); triangles.Add(back + 2); triangles.Add(back + 3);
        }

        private static Mesh GetCylinderMesh()
        {
            if (cylinderMesh != null) return cylinderMesh;
            const int sides = 20;
            const float radius = 0.5f;
            List<Vector3> vertices = new List<Vector3>();
            List<Vector3> normals = new List<Vector3>();
            List<int> triangles = new List<int>();

            for (int i = 0; i < sides; i++)
            {
                float a0 = (Mathf.PI * 2f * i) / sides;
                float a1 = (Mathf.PI * 2f * (i + 1)) / sides;
                Vector3 n0 = new Vector3(Mathf.Cos(a0), 0f, Mathf.Sin(a0));
                Vector3 n1 = new Vector3(Mathf.Cos(a1), 0f, Mathf.Sin(a1));
                Vector3 p0 = new Vector3(n0.x * radius, -1f, n0.z * radius);
                Vector3 p1 = new Vector3(n1.x * radius, -1f, n1.z * radius);
                Vector3 p2 = new Vector3(n1.x * radius, 1f, n1.z * radius);
                Vector3 p3 = new Vector3(n0.x * radius, 1f, n0.z * radius);
                AddDoubleSidedQuad(vertices, normals, triangles, p0, p1, p2, p3, n0, n1, n1, n0);
            }
            AddCap(vertices, normals, triangles, sides, radius, 1f, Vector3.up);
            AddCap(vertices, normals, triangles, sides, radius, -1f, Vector3.down);

            Mesh mesh = new Mesh();
            mesh.name = "TwinCylinder";
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateBounds();
            cylinderMesh = mesh;
            return cylinderMesh;
        }

        private static void AddDoubleSidedQuad(
            List<Vector3> vertices, List<Vector3> normals, List<int> triangles,
            Vector3 a, Vector3 b, Vector3 c, Vector3 d,
            Vector3 na, Vector3 nb, Vector3 nc, Vector3 nd
        )
        {
            int front = vertices.Count;
            vertices.Add(a); vertices.Add(b); vertices.Add(c); vertices.Add(d);
            normals.Add(na); normals.Add(nb); normals.Add(nc); normals.Add(nd);
            triangles.Add(front); triangles.Add(front + 1); triangles.Add(front + 2);
            triangles.Add(front); triangles.Add(front + 2); triangles.Add(front + 3);

            int back = vertices.Count;
            vertices.Add(a); vertices.Add(d); vertices.Add(c); vertices.Add(b);
            normals.Add(na); normals.Add(nd); normals.Add(nc); normals.Add(nb);
            triangles.Add(back); triangles.Add(back + 1); triangles.Add(back + 2);
            triangles.Add(back); triangles.Add(back + 2); triangles.Add(back + 3);
        }

        private static void AddCap(
            List<Vector3> vertices, List<Vector3> normals, List<int> triangles,
            int sides, float radius, float y, Vector3 normal
        )
        {
            int center = vertices.Count;
            vertices.Add(new Vector3(0f, y, 0f));
            normals.Add(normal);
            for (int i = 0; i < sides; i++)
            {
                float angle = (Mathf.PI * 2f * i) / sides;
                vertices.Add(new Vector3(Mathf.Cos(angle) * radius, y, Mathf.Sin(angle) * radius));
                normals.Add(normal);
            }
            int ringStart = center + 1;

            int backCenter = vertices.Count;
            vertices.Add(new Vector3(0f, y, 0f));
            normals.Add(-normal);
            for (int i = 0; i < sides; i++)
            {
                float angle = (Mathf.PI * 2f * i) / sides;
                vertices.Add(new Vector3(Mathf.Cos(angle) * radius, y, Mathf.Sin(angle) * radius));
                normals.Add(-normal);
            }
            int backRingStart = backCenter + 1;

            for (int i = 0; i < sides; i++)
            {
                int next = (i + 1) % sides;
                triangles.Add(center); triangles.Add(ringStart + next); triangles.Add(ringStart + i);
                triangles.Add(backCenter); triangles.Add(backRingStart + i); triangles.Add(backRingStart + next);
            }
        }

        private static Mesh GetSphereMesh()
        {
            if (sphereMesh != null) return sphereMesh;
            sphereMesh = BuildSuperQuadric("TwinSphere", 1f, 18, 12);
            return sphereMesh;
        }

        private static Mesh GetRoundedBoxMesh()
        {
            if (roundedBoxMesh != null) return roundedBoxMesh;
            roundedBoxMesh = BuildSuperQuadric("TwinRoundedBox", 0.32f, 24, 14);
            return roundedBoxMesh;
        }

        private static Mesh BuildSuperQuadric(string name, float exponent, int lonSegments, int latSegments)
        {
            List<Vector3> vertices = new List<Vector3>();
            List<int> triangles = new List<int>();
            for (int lat = 0; lat <= latSegments; lat++)
            {
                float v = -Mathf.PI * 0.5f + Mathf.PI * (float)lat / latSegments;
                float cv = Mathf.Cos(v);
                float sv = Mathf.Sin(v);
                for (int lon = 0; lon <= lonSegments; lon++)
                {
                    float u = 2f * Mathf.PI * (float)lon / lonSegments;
                    float cu = Mathf.Cos(u);
                    float su = Mathf.Sin(u);
                    float px = SignPow(cv, exponent) * SignPow(cu, exponent);
                    float py = SignPow(sv, exponent);
                    float pz = SignPow(cv, exponent) * SignPow(su, exponent);
                    vertices.Add(new Vector3(px, py, pz) * 0.5f);
                }
            }

            int stride = lonSegments + 1;
            for (int lat = 0; lat < latSegments; lat++)
            {
                for (int lon = 0; lon < lonSegments; lon++)
                {
                    int a = lat * stride + lon;
                    int b = a + stride;
                    int c = b + 1;
                    int d = a + 1;
                    triangles.Add(a); triangles.Add(b); triangles.Add(c);
                    triangles.Add(a); triangles.Add(c); triangles.Add(d);
                }
            }

            Mesh mesh = new Mesh();
            mesh.name = name;
            mesh.SetVertices(vertices);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals();

            Vector3[] normals = mesh.normals;
            float facing = 0f;
            for (int i = 0; i < vertices.Count; i++) facing += Vector3.Dot(normals[i], vertices[i]);
            if (facing < 0f)
            {
                int[] tris = mesh.triangles;
                for (int i = 0; i < tris.Length; i += 3)
                {
                    int temp = tris[i + 1];
                    tris[i + 1] = tris[i + 2];
                    tris[i + 2] = temp;
                }
                mesh.triangles = tris;
                mesh.RecalculateNormals();
            }
            mesh.RecalculateBounds();
            return mesh;
        }

        private static float SignPow(float value, float exponent)
        {
            float abs = Mathf.Abs(value);
            if (abs < 0.000001f) return 0f;
            return Mathf.Sign(value) * Mathf.Pow(abs, exponent);
        }
    }
}
