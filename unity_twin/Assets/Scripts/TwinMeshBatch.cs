using System.Collections.Generic;
using UnityEngine;

namespace AgvTwin
{
    /// <summary>
    /// 把大量静态几何体（货架、纸箱、地面标线等）合并成一个 Mesh，显著减少 WebGL draw call。
    /// 所有面使用双面顶点，避免绕序问题。
    /// </summary>
    public class TwinMeshBatch
    {
        private readonly List<Vector3> vertices = new List<Vector3>();
        private readonly List<Vector3> normals = new List<Vector3>();
        private readonly List<int> triangles = new List<int>();

        public bool IsEmpty { get { return vertices.Count == 0; } }

        public void AddBox(Vector3 center, Vector3 size)
        {
            AddBox(center, size, Quaternion.identity);
        }

        public void AddBox(Vector3 center, Vector3 size, Quaternion rotation)
        {
            Vector3 ex = rotation * new Vector3(size.x, 0f, 0f);
            Vector3 ey = rotation * new Vector3(0f, size.y, 0f);
            Vector3 ez = rotation * new Vector3(0f, 0f, size.z);
            Vector3 c000 = center - ex * 0.5f - ey * 0.5f - ez * 0.5f;
            Vector3 c100 = center + ex * 0.5f - ey * 0.5f - ez * 0.5f;
            Vector3 c010 = center - ex * 0.5f + ey * 0.5f - ez * 0.5f;
            Vector3 c110 = center + ex * 0.5f + ey * 0.5f - ez * 0.5f;
            Vector3 c001 = center - ex * 0.5f - ey * 0.5f + ez * 0.5f;
            Vector3 c101 = center + ex * 0.5f - ey * 0.5f + ez * 0.5f;
            Vector3 c011 = center - ex * 0.5f + ey * 0.5f + ez * 0.5f;
            Vector3 c111 = center + ex * 0.5f + ey * 0.5f + ez * 0.5f;

            Vector3 nx = rotation * Vector3.right;
            Vector3 ny = rotation * Vector3.up;
            Vector3 nz = rotation * Vector3.forward;

            AddQuadDouble(c000, c100, c110, c010, -nz);
            AddQuadDouble(c001, c101, c111, c011, nz);
            AddQuadDouble(c000, c001, c011, c010, -nx);
            AddQuadDouble(c100, c101, c111, c110, nx);
            AddQuadDouble(c000, c100, c101, c001, -ny);
            AddQuadDouble(c010, c110, c111, c011, ny);
        }

        public void AddFlatQuad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, float y)
        {
            a.y = y; b.y = y; c.y = y; d.y = y;
            AddQuadDouble(a, b, c, d, Vector3.up);
        }

        public void AddFlatRect(float xMin, float zMin, float xMax, float zMax, float y)
        {
            AddFlatQuad(
                new Vector3(xMin, y, zMin), new Vector3(xMax, y, zMin),
                new Vector3(xMax, y, zMax), new Vector3(xMin, y, zMax), y
            );
        }

        public void AddFlatLine(Vector3 from, Vector3 to, float width, float y)
        {
            Vector3 direction = new Vector3(to.x - from.x, 0f, to.z - from.z);
            if (direction.sqrMagnitude < 0.000001f) return;
            direction.Normalize();
            Vector3 perpendicular = new Vector3(-direction.z, 0f, direction.x) * (width * 0.5f);
            AddFlatQuad(from - perpendicular, from + perpendicular, to + perpendicular, to - perpendicular, y);
        }

        public void AddFlatRectOutline(float xMin, float zMin, float xMax, float zMax, float width, float y)
        {
            AddFlatLine(new Vector3(xMin, 0f, zMin), new Vector3(xMax, 0f, zMin), width, y);
            AddFlatLine(new Vector3(xMax, 0f, zMin), new Vector3(xMax, 0f, zMax), width, y);
            AddFlatLine(new Vector3(xMax, 0f, zMax), new Vector3(xMin, 0f, zMax), width, y);
            AddFlatLine(new Vector3(xMin, 0f, zMax), new Vector3(xMin, 0f, zMin), width, y);
        }

        public void AddFlatDashedLine(Vector3 from, Vector3 to, float width, float y, float dashLength, float gapLength)
        {
            Vector3 direction = new Vector3(to.x - from.x, 0f, to.z - from.z);
            float total = direction.magnitude;
            if (total < 0.01f) return;
            direction /= total;
            float cursor = 0f;
            while (cursor < total)
            {
                float end = Mathf.Min(cursor + dashLength, total);
                AddFlatLine(from + direction * cursor, from + direction * end, width, y);
                cursor += dashLength + gapLength;
            }
        }

        public void AddFlatArrow(Vector3 center, float yawDegrees, float length, float width, float y)
        {
            Quaternion rotation = Quaternion.Euler(0f, yawDegrees, 0f);
            Vector3 shaftA = center + rotation * new Vector3(-width * 0.5f, 0f, -length * 0.5f);
            Vector3 shaftB = center + rotation * new Vector3(width * 0.5f, 0f, -length * 0.5f);
            Vector3 shaftC = center + rotation * new Vector3(width * 0.5f, 0f, length * 0.08f);
            Vector3 shaftD = center + rotation * new Vector3(-width * 0.5f, 0f, length * 0.08f);
            AddFlatQuad(shaftA, shaftB, shaftC, shaftD, y);

            Vector3 tip = center + rotation * new Vector3(0f, 0f, length * 0.52f);
            Vector3 headL = center + rotation * new Vector3(-width * 1.9f, 0f, length * 0.02f);
            Vector3 headR = center + rotation * new Vector3(width * 1.9f, 0f, length * 0.02f);
            AddFlatTriangle(headL, headR, tip, y);
        }

        public void AddFlatTriangle(Vector3 a, Vector3 b, Vector3 c, float y)
        {
            a.y = y; b.y = y; c.y = y;
            int first = vertices.Count;
            vertices.Add(a); vertices.Add(b); vertices.Add(c);
            normals.Add(Vector3.up); normals.Add(Vector3.up); normals.Add(Vector3.up);
            triangles.Add(first); triangles.Add(first + 1); triangles.Add(first + 2);

            int back = vertices.Count;
            vertices.Add(a); vertices.Add(c); vertices.Add(b);
            normals.Add(Vector3.down); normals.Add(Vector3.down); normals.Add(Vector3.down);
            triangles.Add(back); triangles.Add(back + 1); triangles.Add(back + 2);
        }

        public void AddFlatDisc(Vector3 center, float radius, float y, int segments)
        {
            if (segments < 3) segments = 3;
            Vector3 c = new Vector3(center.x, y, center.z);
            for (int i = 0; i < segments; i++)
            {
                float a0 = Mathf.PI * 2f * i / segments;
                float a1 = Mathf.PI * 2f * (i + 1) / segments;
                Vector3 p0 = new Vector3(center.x + Mathf.Cos(a0) * radius, y, center.z + Mathf.Sin(a0) * radius);
                Vector3 p1 = new Vector3(center.x + Mathf.Cos(a1) * radius, y, center.z + Mathf.Sin(a1) * radius);
                AddFlatTriangle(c, p0, p1, y);
            }
        }

        public void AddFlatRing(Vector3 center, float innerRadius, float outerRadius, float y, int segments)
        {
            if (segments < 3) segments = 3;
            for (int i = 0; i < segments; i++)
            {
                float a0 = Mathf.PI * 2f * i / segments;
                float a1 = Mathf.PI * 2f * (i + 1) / segments;
                float c0 = Mathf.Cos(a0), s0 = Mathf.Sin(a0);
                float c1 = Mathf.Cos(a1), s1 = Mathf.Sin(a1);
                Vector3 inner0 = new Vector3(center.x + c0 * innerRadius, y, center.z + s0 * innerRadius);
                Vector3 outer0 = new Vector3(center.x + c0 * outerRadius, y, center.z + s0 * outerRadius);
                Vector3 inner1 = new Vector3(center.x + c1 * innerRadius, y, center.z + s1 * innerRadius);
                Vector3 outer1 = new Vector3(center.x + c1 * outerRadius, y, center.z + s1 * outerRadius);
                AddFlatQuad(inner0, outer0, outer1, inner1, y);
            }
        }

        public void AddCylinder(Vector3 center, float radius, float length, Quaternion rotation, int sides)
        {
            if (sides < 3) sides = 3;
            float half = length * 0.5f;
            Vector3 axis = rotation * Vector3.up;
            for (int i = 0; i < sides; i++)
            {
                float a0 = Mathf.PI * 2f * i / sides;
                float a1 = Mathf.PI * 2f * (i + 1) / sides;
                Vector3 n0 = rotation * new Vector3(Mathf.Cos(a0), 0f, Mathf.Sin(a0));
                Vector3 n1 = rotation * new Vector3(Mathf.Cos(a1), 0f, Mathf.Sin(a1));
                Vector3 p0 = center + rotation * new Vector3(Mathf.Cos(a0) * radius, -half, Mathf.Sin(a0) * radius);
                Vector3 p1 = center + rotation * new Vector3(Mathf.Cos(a1) * radius, -half, Mathf.Sin(a1) * radius);
                Vector3 p2 = center + rotation * new Vector3(Mathf.Cos(a1) * radius, half, Mathf.Sin(a1) * radius);
                Vector3 p3 = center + rotation * new Vector3(Mathf.Cos(a0) * radius, half, Mathf.Sin(a0) * radius);
                AddQuadDoubleNormals(p0, p1, p2, p3, n0, n1, n1, n0);
            }
            AddCylinderCap(center + axis * half, radius, rotation, sides, axis);
            AddCylinderCap(center - axis * half, radius, rotation, sides, -axis);
        }

        private void AddCylinderCap(Vector3 center, float radius, Quaternion rotation, int sides, Vector3 normal)
        {
            for (int i = 0; i < sides; i++)
            {
                float a0 = Mathf.PI * 2f * i / sides;
                float a1 = Mathf.PI * 2f * (i + 1) / sides;
                Vector3 p0 = center + rotation * new Vector3(Mathf.Cos(a0) * radius, 0f, Mathf.Sin(a0) * radius);
                Vector3 p1 = center + rotation * new Vector3(Mathf.Cos(a1) * radius, 0f, Mathf.Sin(a1) * radius);
                int front = vertices.Count;
                vertices.Add(center); vertices.Add(p0); vertices.Add(p1);
                normals.Add(normal); normals.Add(normal); normals.Add(normal);
                triangles.Add(front); triangles.Add(front + 1); triangles.Add(front + 2);

                int back = vertices.Count;
                vertices.Add(center); vertices.Add(p1); vertices.Add(p0);
                normals.Add(-normal); normals.Add(-normal); normals.Add(-normal);
                triangles.Add(back); triangles.Add(back + 1); triangles.Add(back + 2);
            }
        }

        private void AddQuadDouble(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 normal)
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

        private void AddQuadDoubleNormals(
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

        public GameObject Build(
            string name, Transform parent, Material material,
            bool castShadows, bool receiveShadows
        )
        {
            if (vertices.Count == 0) return null;
            Mesh mesh = new Mesh();
            mesh.name = name;
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateBounds();

            GameObject go = new GameObject(name);
            if (parent != null) go.transform.SetParent(parent, false);
            MeshFilter filter = go.AddComponent<MeshFilter>();
            filter.sharedMesh = mesh;
            MeshRenderer renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = castShadows
                ? UnityEngine.Rendering.ShadowCastingMode.On
                : UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = receiveShadows;
            return go;
        }
    }
}
