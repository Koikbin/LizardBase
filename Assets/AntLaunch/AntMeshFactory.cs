using System.Collections.Generic;
using UnityEngine;

// 程式產生的極簡螞蟻網格:腹、胸、頭三顆壓扁的球,沿 +Z(頭朝 +Z),約 360 個三角形。
// 原本的 AntRoot 一隻約 17000 個三角形、133 個 renderer,瀑布同時幾十隻會撐不住。
public static class AntMeshFactory
{
    // length = 頭到尾的總長度(世界單位)
    public static Mesh Create(float length)
    {
        var verts = new List<Vector3>();
        var normals = new List<Vector3>();
        var tris = new List<int>();

        // 單位長度 1 的比例:中心 z、半徑 (x 左右, y 上下, z 前後)
        AddEllipsoid(verts, normals, tris, new Vector3(0f, 0.02f, -0.27f), new Vector3(0.16f, 0.14f, 0.23f));  // 腹
        AddEllipsoid(verts, normals, tris, new Vector3(0f, 0.03f, 0.05f), new Vector3(0.09f, 0.08f, 0.12f));   // 胸
        AddEllipsoid(verts, normals, tris, new Vector3(0f, 0.04f, 0.33f), new Vector3(0.11f, 0.10f, 0.12f));   // 頭

        for (int i = 0; i < verts.Count; i++) verts[i] *= length;

        var mesh = new Mesh { name = "AntProxy" };
        mesh.SetVertices(verts);
        mesh.SetNormals(normals);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateBounds();
        return mesh;
    }

    static void AddEllipsoid(List<Vector3> v, List<Vector3> n, List<int> t, Vector3 c, Vector3 r)
    {
        const int lon = 10, lat = 6;
        int start = v.Count;
        for (int i = 0; i <= lat; i++)
        {
            float a = Mathf.PI * i / lat;          // 0 = 前端,PI = 後端(沿 Z)
            float sa = Mathf.Sin(a), ca = Mathf.Cos(a);
            for (int j = 0; j <= lon; j++)
            {
                float b = 2f * Mathf.PI * j / lon;
                var unit = new Vector3(sa * Mathf.Cos(b), sa * Mathf.Sin(b), ca);
                v.Add(c + Vector3.Scale(unit, r));
                // 橢球的法線 = 單位球法線除以半徑平方再正規化
                n.Add(new Vector3(unit.x / (r.x * r.x), unit.y / (r.y * r.y), unit.z / (r.z * r.z)).normalized);
            }
        }
        for (int i = 0; i < lat; i++)
        {
            for (int j = 0; j < lon; j++)
            {
                int a0 = start + i * (lon + 1) + j;
                int a1 = a0 + lon + 1;
                t.Add(a0); t.Add(a1); t.Add(a0 + 1);
                t.Add(a0 + 1); t.Add(a1); t.Add(a1 + 1);
            }
        }
    }
}
