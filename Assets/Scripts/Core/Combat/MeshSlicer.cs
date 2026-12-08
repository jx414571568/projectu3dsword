using System.Collections.Generic;
using UnityEngine;

namespace Sword.Core.Combat
{
    /// <summary>
    /// 网格平面切分（2026-11-21「一分为二」改造）：把原 Mesh 按世界空间平面切成两半，
    /// 保留原有 UV/法线/材质，并对切口做封口三角化——切开后两半仍是原模型的形状与样式，
    /// 不再生成方块碎块。仅用于视觉表现，不参与玩法判定。
    /// 限制：合并所有子网格为一个（当前可切目标均为单材质）；切面为非凸轮廓时封口可能重叠。
    /// </summary>
    public static class MeshSlicer
    {
        private const float Eps = 1e-5f;

        private struct Vert
        {
            public Vector3 P;
            public Vector3 N;
            public Vector2 Uv;
        }

        /// <summary>
        /// 切分 <paramref name="source"/>。<paramref name="origin"/> 是输出网格的局部原点
        /// （顶点写为 世界坐标 − origin）。失败（不可读/空网格）返回 false。
        /// </summary>
        public static bool Slice(Mesh source, Transform sourceTransform, Plane planeWorld, Vector3 origin,
            out Mesh positive, out Mesh negative)
        {
            positive = null;
            negative = null;
            if (source == null || sourceTransform == null) return false;
            if (!source.isReadable) return false;

            Vector3[] srcVerts = source.vertices;
            Vector3[] srcNormals = source.normals;
            Vector2[] srcUv = source.uv;
            int[] tris = source.triangles;
            if (srcVerts == null || srcVerts.Length == 0 || tris == null || tris.Length < 3) return false;

            var worldP = new Vector3[srcVerts.Length];
            var worldN = new Vector3[srcVerts.Length];
            for (int i = 0; i < srcVerts.Length; i++)
            {
                worldP[i] = sourceTransform.TransformPoint(srcVerts[i]);
                worldN[i] = srcNormals != null && i < srcNormals.Length
                    ? sourceTransform.TransformDirection(srcNormals[i]).normalized
                    : Vector3.up;
            }

            var posVerts = new List<Vert>(tris.Length);
            var posTris = new List<int>(tris.Length);
            var posCapTris = new List<int>(64);
            var negVerts = new List<Vert>(tris.Length);
            var negTris = new List<int>(tris.Length);
            var negCapTris = new List<int>(64);
            var capSegments = new List<(Vert A, Vert B)>(32);

            for (int t = 0; t < tris.Length; t += 3)
            {
                int i0 = tris[t], i1 = tris[t + 1], i2 = tris[t + 2];
                if (i0 >= srcVerts.Length || i1 >= srcVerts.Length || i2 >= srcVerts.Length) continue;

                Vert Make(int idx) => new Vert
                {
                    P = worldP[idx],
                    N = worldN[idx],
                    Uv = srcUv != null && idx < srcUv.Length ? srcUv[idx] : Vector2.zero,
                };

                Vert a = Make(i0), b = Make(i1), c = Make(i2);
                float da = planeWorld.GetDistanceToPoint(a.P);
                float db = planeWorld.GetDistanceToPoint(b.P);
                float dc = planeWorld.GetDistanceToPoint(c.P);

                if (da > Eps && db > Eps && dc > Eps)
                {
                    AddTri(posVerts, posTris, a, b, c);
                }
                else if (da < -Eps && db < -Eps && dc < -Eps)
                {
                    AddTri(negVerts, negTris, a, b, c);
                }
                else
                {
                    // 跨平面：按原绕序重建正/负两个多边形（边界点同时进两侧，防裂缝）
                    var polyPos = new List<Vert>(4);
                    var polyNeg = new List<Vert>(4);
                    var crossings = new List<Vert>(2);

                    void Edge(Vert x, Vert y, float dx, float dy)
                    {
                        if (dx >= -Eps) polyPos.Add(x);
                        if (dx <= Eps) polyNeg.Add(x);
                        if ((dx > Eps && dy < -Eps) || (dx < -Eps && dy > Eps))
                        {
                            float k = dx / (dx - dy);
                            Vert m = new Vert
                            {
                                P = Vector3.LerpUnclamped(x.P, y.P, k),
                                N = Vector3.LerpUnclamped(x.N, y.N, k).normalized,
                                Uv = Vector2.LerpUnclamped(x.Uv, y.Uv, k),
                            };
                            polyPos.Add(m);
                            polyNeg.Add(m);
                            crossings.Add(m);
                        }
                    }

                    Edge(a, b, da, db);
                    Edge(b, c, db, dc);
                    Edge(c, a, dc, da);

                    Fan(polyPos, posVerts, posTris);
                    Fan(polyNeg, negVerts, negTris);

                    if (crossings.Count == 2) capSegments.Add((crossings[0], crossings[1]));
                }
            }

            // 封口：交线段与质心扇形三角化（凸截面正确；灰盒目标均满足）
            if (capSegments.Count > 0)
            {
                Vector3 centroid = Vector3.zero;
                int count = 0;
                foreach (var seg in capSegments) { centroid += seg.A.P + seg.B.P; count += 2; }
                centroid /= Mathf.Max(1, count);

                Vector3 normal = planeWorld.normal;
                // 正半体占据 +N 一侧，其切面朝 -N；负半体切面朝 +N
                BuildCap(capSegments, centroid, -normal, posVerts, posCapTris);
                BuildCap(capSegments, centroid, normal, negVerts, negCapTris);
            }

            positive = Build(posVerts, posTris, posCapTris, origin);
            negative = Build(negVerts, negTris, negCapTris, origin);
            return positive != null || negative != null;
        }

        private static void AddTri(List<Vert> verts, List<int> tris, Vert a, Vert b, Vert c)
        {
            int start = verts.Count;
            verts.Add(a); verts.Add(b); verts.Add(c);
            tris.Add(start); tris.Add(start + 1); tris.Add(start + 2);
        }

        private static void Fan(List<Vert> poly, List<Vert> verts, List<int> tris)
        {
            if (poly.Count < 3) return;
            int start = verts.Count;
            for (int i = 0; i < poly.Count; i++) verts.Add(poly[i]);
            for (int i = 1; i < poly.Count - 1; i++)
            {
                tris.Add(start);
                tris.Add(start + i);
                tris.Add(start + i + 1);
            }
        }

        private static void BuildCap(List<(Vert A, Vert B)> segments, Vector3 centroid, Vector3 desiredNormal,
            List<Vert> verts, List<int> tris)
        {
            var c = new Vert { P = centroid, N = desiredNormal, Uv = Vector2.zero };
            int cIndex = verts.Count;
            verts.Add(c);

            foreach (var seg in segments)
            {
                Vert a = seg.A, b = seg.B;
                Vector3 geoNormal = Vector3.Cross(b.P - a.P, c.P - a.P);
                if (Vector3.Dot(geoNormal, desiredNormal) < 0f) { Vert tmp = a; a = b; b = tmp; }

                int ia = verts.Count; verts.Add(a);
                int ib = verts.Count; verts.Add(b);
                tris.Add(cIndex); tris.Add(ia); tris.Add(ib);
            }
        }

        private static Mesh Build(List<Vert> verts, List<int> surfaceTris, List<int> capTris, Vector3 origin)
        {
            if (verts.Count == 0 || surfaceTris.Count < 3) return null;

            var mesh = new Mesh { name = "SliceHalf" };
            if (verts.Count > 65000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;

            var p = new Vector3[verts.Count];
            var n = new Vector3[verts.Count];
            var uv = new Vector2[verts.Count];
            for (int i = 0; i < verts.Count; i++)
            {
                p[i] = verts[i].P - origin;
                n[i] = verts[i].N;
                uv[i] = verts[i].Uv;
            }
            mesh.vertices = p;
            mesh.normals = n;
            mesh.uv = uv;

            // 两个子网格：0=原表面（原材质），1=切面封口（双面断面材质）
            if (capTris.Count >= 3)
            {
                mesh.subMeshCount = 2;
                mesh.SetTriangles(surfaceTris, 0);
                mesh.SetTriangles(capTris, 1);
            }
            else
            {
                mesh.subMeshCount = 1;
                mesh.SetTriangles(surfaceTris, 0);
            }

            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>取可用于切分的网格：普通 MeshRenderer 用 sharedMesh；蒙皮网格烘焙当前姿势为静态网格。</summary>
        public static Mesh GetSliceableMesh(Renderer renderer, out Transform meshTransform, out bool temporary)
        {
            meshTransform = renderer != null ? renderer.transform : null;
            temporary = false;
            if (renderer == null) return null;

            if (renderer is SkinnedMeshRenderer smr)
            {
                if (smr.sharedMesh == null) return null;
                var baked = new Mesh { name = "BakedSlice" };
                smr.BakeMesh(baked);
                temporary = true;
                return baked;
            }

            var mf = renderer.GetComponent<MeshFilter>();
            if (mf == null || mf.sharedMesh == null) return null;
            return mf.sharedMesh;
        }
    }
}
