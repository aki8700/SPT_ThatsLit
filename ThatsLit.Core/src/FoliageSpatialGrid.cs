using System;
using System.Collections.Generic;
using UnityEngine;

namespace ThatsLit
{
    /// <summary>
    /// Flat, allocation-free hashed 2D XZ conservative broadphase over static scene foliage colliders.
    /// Built lazily once per raid (and invalidated on additive scene loads) to skip per-move
    /// Physics.OverlapSphereNonAlloc queries when no static foliage collider can possibly intersect
    /// the 4m query sphere. When any candidate collider's conservative 3D AABB intersects the query
    /// sphere, the caller runs the exact PhysX Physics.OverlapSphereNonAlloc query so collider
    /// geometry, Terrain/player/Rigidbody semantics, ordering, and scores remain 100% bit-identical
    /// to vanilla PhysX.
    ///
    /// Contract: assumes map foliage colliders are static scene geometry that do not move, change
    /// layers into foliageLayerMask, or spawn dynamically inside an already-loaded scene without a
    /// SceneManager.sceneLoaded event. Can be disabled live via EnableFoliageSpatialGrid if a mod
    /// spawns dynamic foliage colliders mid-raid.
    /// </summary>
    internal sealed class FoliageSpatialGrid
    {
        private const float CellSize = 8.0f;
        private const float InvCellSize = 1.0f / CellSize;
        private const int MaxCellsPerCollider = 64;
        private const int MaxOversizedEntries = 64;
        private const int MaxQueryCellsPerAxis = 8;
        private const float MaxSafeCoord = 50000.0f;
        private const int MaxUniqueCells = 1 << 18;
        private const int MaxTableSize = 1 << 19;

        private enum AabbResult
        {
            Ok,
            Skip,
            Fallback
        }

        private struct BroadphaseEntry
        {
            public Collider collider;
            public Vector3 boundsMin;
            public Vector3 boundsMax;
        }

        private struct CellBucket
        {
            public long key;
            public int start;
            public int count;
        }

        private struct CellEntryPair
        {
            public int cellId;
            public int entryIdx;
        }

        private readonly int _layerMask;
        private readonly BroadphaseEntry[] _entries;
        private readonly CellBucket[] _buckets;
        private readonly int _bucketMask;
        private readonly int[] _cellEntries;
        private readonly int[] _oversizedEntries;
        private readonly float _worldMinX, _worldMaxX, _worldMinY, _worldMaxY, _worldMinZ, _worldMaxZ;

        public int EntryCount => _entries.Length;
        public int CellCount { get; }

        private FoliageSpatialGrid(
            int layerMask,
            BroadphaseEntry[] entries,
            CellBucket[] buckets,
            int[] cellEntries,
            int[] oversizedEntries,
            int cellCount,
            float minX, float maxX, float minY, float maxY, float minZ, float maxZ)
        {
            _layerMask = layerMask;
            _entries = entries;
            _buckets = buckets;
            _bucketMask = buckets.Length - 1;
            _cellEntries = cellEntries;
            _oversizedEntries = oversizedEntries;
            CellCount = cellCount;
            _worldMinX = minX;
            _worldMaxX = maxX;
            _worldMinY = minY;
            _worldMaxY = maxY;
            _worldMinZ = minZ;
            _worldMaxZ = maxZ;
        }

        internal static FoliageSpatialGrid Build(LayerMask foliageLayerMask)
        {
            int mask = foliageLayerMask.value;
            if (mask == 0)
                return null;

            Collider[] allColliders = UnityEngine.Object.FindObjectsOfType<Collider>(true);
            if (allColliders == null || allColliders.Length == 0)
                return null;

            // Collect all Rigidbody transforms once so parent-hierarchy checks use managed HashSet lookups
            // instead of repeated per-node GetComponent<Rigidbody>() native ICalls.
            Rigidbody[] allRigidbodies = UnityEngine.Object.FindObjectsOfType<Rigidbody>(true);
            HashSet<Transform> rbTransforms = null;
            if (allRigidbodies != null && allRigidbodies.Length > 0)
            {
                rbTransforms = new HashSet<Transform>();
                for (int i = 0; i < allRigidbodies.Length; i++)
                {
                    Rigidbody rb = allRigidbodies[i];
                    if (rb != null)
                        rbTransforms.Add(rb.transform);
                }
            }

            var entriesList = new List<BroadphaseEntry>(1024);
            var cellToId = new Dictionary<long, int>(2048);
            var cellKeys = new List<long>(2048);
            var cellCounts = new List<int>(2048);
            var cellPairs = new List<CellEntryPair>(4096);
            var oversizedList = new List<int>();
            var verifiedSafeParents = new HashSet<Transform>();
            var walkScratch = new List<Transform>(16);
            var meshBoundsCache = new Dictionary<Mesh, Bounds>(64);

            float worldMinX = float.PositiveInfinity;
            float worldMaxX = float.NegativeInfinity;
            float worldMinY = float.PositiveInfinity;
            float worldMaxY = float.NegativeInfinity;
            float worldMinZ = float.PositiveInfinity;
            float worldMaxZ = float.NegativeInfinity;

            for (int i = 0; i < allColliders.Length; i++)
            {
                Collider c = allColliders[i];
                if (c == null) continue;
                GameObject go = c.gameObject;
                // Check layer mask before go.scene.IsValid() to avoid scene ICalls on non-foliage colliders.
                if ((mask & (1 << go.layer)) == 0) continue;
                if (!go.scene.IsValid()) continue;

                // Single-pass parent-hierarchy walk to detect both player-root (layer 8) and ancestor Rigidbodies,
                // caching verified non-player-root, Rigidbody-free parent containers across sibling foliage colliders.
                Transform t = go.transform;
                Transform cur = t;
                bool hasRbInHierarchy = false;
                bool reachedSafeParent = false;
                walkScratch.Clear();
                while (cur != null)
                {
                    if (verifiedSafeParents.Contains(cur))
                    {
                        reachedSafeParent = true;
                        break;
                    }
                    if (rbTransforms != null && rbTransforms.Contains(cur))
                        hasRbInHierarchy = true;
                    walkScratch.Add(cur);
                    cur = cur.parent;
                }

                if (!reachedSafeParent)
                {
                    // Player-root colliders (layer 8) are skipped by vanilla UpdateFoliageScore and cannot contribute score.
                    Transform root = walkScratch[walkScratch.Count - 1];
                    if (root.gameObject.layer == 8) continue;
                    if (!hasRbInHierarchy)
                    {
                        for (int w = 1; w < walkScratch.Count; w++)
                            verifiedSafeParents.Add(walkScratch[w]);
                    }
                }

                // If any non-player dynamic (Rigidbody) collider exists on foliageLayerMask, fall back cleanly to PhysX.
                // Check both attachedRigidbody and parent hierarchy so inactive dynamic colliders are also caught.
                if (hasRbInHierarchy || c.attachedRigidbody != null)
                    return null;

                // Vanilla UpdateFoliageScore skips TerrainCollider when scoring; it cannot contribute score on its own.
                if (c.TryCast<TerrainCollider>() != null) continue;

                // Compute a mathematically conservative 3D world AABB (works even if inactive, rotated, negative-scaled, or sheared).
                // Empty MeshColliders (sharedMesh == null) have no geometry and are skipped; unknown inactive colliders fall back to PhysX.
                AabbResult aabbResult = ComputeConservativeAabb(c, go, t, meshBoundsCache, out Vector3 boundsMin, out Vector3 boundsMax);
                if (aabbResult == AabbResult.Skip)
                    continue;
                if (aabbResult != AabbResult.Ok)
                    return null;

                int entryIdx = entriesList.Count;
                entriesList.Add(new BroadphaseEntry
                {
                    collider = c,
                    boundsMin = boundsMin,
                    boundsMax = boundsMax
                });

                if (boundsMin.x < worldMinX) worldMinX = boundsMin.x;
                if (boundsMax.x > worldMaxX) worldMaxX = boundsMax.x;
                if (boundsMin.y < worldMinY) worldMinY = boundsMin.y;
                if (boundsMax.y > worldMaxY) worldMaxY = boundsMax.y;
                if (boundsMin.z < worldMinZ) worldMinZ = boundsMin.z;
                if (boundsMax.z > worldMaxZ) worldMaxZ = boundsMax.z;

                // Outlier coordinate guard: route extreme-coordinate colliders to oversized list before FloorToInt.
                if (boundsMin.x < -MaxSafeCoord || boundsMax.x > MaxSafeCoord
                 || boundsMin.z < -MaxSafeCoord || boundsMax.z > MaxSafeCoord)
                {
                    oversizedList.Add(entryIdx);
                    if (oversizedList.Count > MaxOversizedEntries)
                        return null;
                    continue;
                }

                int minCx = Mathf.FloorToInt(boundsMin.x * InvCellSize);
                int maxCx = Mathf.FloorToInt(boundsMax.x * InvCellSize);
                int minCz = Mathf.FloorToInt(boundsMin.z * InvCellSize);
                int maxCz = Mathf.FloorToInt(boundsMax.z * InvCellSize);

                long spanX = (long)maxCx - (long)minCx + 1L;
                long spanZ = (long)maxCz - (long)minCz + 1L;
                if (spanX <= 0 || spanZ <= 0
                 || spanX > MaxCellsPerCollider || spanZ > MaxCellsPerCollider
                 || spanX * spanZ > MaxCellsPerCollider)
                {
                    oversizedList.Add(entryIdx);
                    if (oversizedList.Count > MaxOversizedEntries)
                        return null;
                    continue;
                }

                for (int cx = minCx; cx <= maxCx; cx++)
                {
                    for (int cz = minCz; cz <= maxCz; cz++)
                    {
                        long key = PackCellKey(cx, cz);
                        if (!cellToId.TryGetValue(key, out int cellId))
                        {
                            if (cellKeys.Count >= MaxUniqueCells)
                                return null;
                            cellId = cellKeys.Count;
                            cellToId.Add(key, cellId);
                            cellKeys.Add(key);
                            cellCounts.Add(1);
                        }
                        else
                        {
                            cellCounts[cellId]++;
                        }
                        cellPairs.Add(new CellEntryPair { cellId = cellId, entryIdx = entryIdx });
                    }
                }
            }

            if (entriesList.Count == 0)
            {
                return new FoliageSpatialGrid(
                    mask,
                    Array.Empty<BroadphaseEntry>(),
                    Array.Empty<CellBucket>(),
                    Array.Empty<int>(),
                    Array.Empty<int>(),
                    0,
                    worldMinX, worldMaxX, worldMinY, worldMaxY, worldMinZ, worldMaxZ);
            }

            int uniqueCells = cellKeys.Count;
            int tableSize = 16;
            int minTableSize = Math.Max(16, uniqueCells * 2);
            while (tableSize < minTableSize && tableSize < MaxTableSize)
                tableSize <<= 1;
            if (uniqueCells >= tableSize)
                return null;

            int totalCellRefs = cellPairs.Count;
            var buckets = new CellBucket[tableSize];
            var cellEntries = new int[totalCellRefs];
            var cellWritePos = new int[uniqueCells];
            int maskBits = tableSize - 1;
            int writePos = 0;

            // Pass 1: assign open-addressed slots and prefix-sum CSR bucket ranges.
            for (int cid = 0; cid < uniqueCells; cid++)
            {
                long key = cellKeys[cid];
                int count = cellCounts[cid];

                int slot = HashKey(key, maskBits);
                while (buckets[slot].count != 0)
                    slot = (slot + 1) & maskBits;

                buckets[slot] = new CellBucket
                {
                    key = key,
                    start = writePos,
                    count = count
                };
                cellWritePos[cid] = writePos;
                writePos += count;
            }

            // Pass 2: scatter flat cellPairs directly into CSR cellEntries via O(1) cellId indexing.
            for (int i = 0; i < totalCellRefs; i++)
            {
                CellEntryPair pair = cellPairs[i];
                cellEntries[cellWritePos[pair.cellId]++] = pair.entryIdx;
            }

            return new FoliageSpatialGrid(
                mask,
                entriesList.ToArray(),
                buckets,
                cellEntries,
                oversizedList.ToArray(),
                uniqueCells,
                worldMinX, worldMaxX, worldMinY, worldMaxY, worldMinZ, worldMaxZ);
        }

        /// <summary>
        /// Computes a mathematically conservative world-space 3D AABB that encloses the collider under
        /// arbitrary rotation, negative scale, or shear, even when the collider is inactive at build time.
        /// For Sphere/Capsule, uses Gershgorin's theorem on the Gram matrix (sqrt(||A^T A||_inf) >= ||A||_2),
        /// which is a guaranteed upper bound on maximum vector stretching for any 3x3 linear map.
        /// </summary>
        private static AabbResult ComputeConservativeAabb(
            Collider c,
            GameObject go,
            Transform t,
            Dictionary<Mesh, Bounds> meshBoundsCache,
            out Vector3 boundsMin,
            out Vector3 boundsMax)
        {
            boundsMin = default;
            boundsMax = default;

            // If active & enabled, we also union with PhysX's own c.bounds for guaranteed conservatism.
            bool hasValidPhysxBounds = false;
            Vector3 physxMin = default;
            Vector3 physxMax = default;
            if (c.enabled && go.activeInHierarchy)
            {
                Bounds physxBounds = c.bounds;
                if (physxBounds.size.sqrMagnitude > 0f)
                {
                    Vector3 pMin = physxBounds.min;
                    Vector3 pMax = physxBounds.max;
                    if (IsFinite(pMin) && IsFinite(pMax))
                    {
                        hasValidPhysxBounds = true;
                        physxMin = pMin;
                        physxMax = pMax;
                    }
                }
            }

            SphereCollider sc;
            BoxCollider bc;
            CapsuleCollider cc;
            MeshCollider mc;
            if ((sc = c.TryCast<SphereCollider>()) != null)
            {
                Matrix4x4 m = t.localToWorldMatrix;
                Vector3 center = m.MultiplyPoint3x4(sc.center);
                float scaleBound = ComputeConservativeStretchBound(m);
                float r = Mathf.Abs(sc.radius) * scaleBound;
                if (!IsFinite(center) || float.IsNaN(r) || float.IsInfinity(r))
                    return AabbResult.Fallback;
                Vector3 ext = new Vector3(r, r, r);
                boundsMin = center - ext;
                boundsMax = center + ext;
            }
            else if ((bc = c.TryCast<BoxCollider>()) != null)
            {
                Matrix4x4 m = t.localToWorldMatrix;
                Bounds b = TransformLocalBox(bc.center, new Vector3(Mathf.Abs(bc.size.x), Mathf.Abs(bc.size.y), Mathf.Abs(bc.size.z)) * 0.5f, m);
                if (!IsFinite(b.min) || !IsFinite(b.max))
                    return AabbResult.Fallback;
                boundsMin = b.min;
                boundsMax = b.max;
            }
            else if ((cc = c.TryCast<CapsuleCollider>()) != null)
            {
                Matrix4x4 m = t.localToWorldMatrix;
                Vector3 center = m.MultiplyPoint3x4(cc.center);
                float scaleBound = ComputeConservativeStretchBound(m);
                float maxLocalExtent = Mathf.Max(Mathf.Abs(cc.height) * 0.5f, Mathf.Abs(cc.radius));
                float r = maxLocalExtent * scaleBound;
                if (!IsFinite(center) || float.IsNaN(r) || float.IsInfinity(r))
                    return AabbResult.Fallback;
                Vector3 ext = new Vector3(r, r, r);
                boundsMin = center - ext;
                boundsMax = center + ext;
            }
            else if ((mc = c.TryCast<MeshCollider>()) != null)
            {
                Mesh sharedMesh = mc.sharedMesh;
                if (sharedMesh == null)
                    return AabbResult.Skip;
                if (!meshBoundsCache.TryGetValue(sharedMesh, out Bounds localB))
                {
                    localB = sharedMesh.bounds;
                    meshBoundsCache[sharedMesh] = localB;
                }
                Matrix4x4 m = t.localToWorldMatrix;
                Bounds b = TransformLocalBox(localB.center, localB.extents, m);
                if (!IsFinite(b.min) || !IsFinite(b.max))
                    return AabbResult.Fallback;
                boundsMin = b.min;
                boundsMax = b.max;
            }
            else if (hasValidPhysxBounds)
            {
                boundsMin = physxMin;
                boundsMax = physxMax;
            }
            else
            {
                // Unknown collider type that is currently inactive: cannot safely bound it.
                return AabbResult.Fallback;
            }

            if (hasValidPhysxBounds)
            {
                boundsMin = Vector3.Min(boundsMin, physxMin);
                boundsMax = Vector3.Max(boundsMax, physxMax);
            }

            // Small safety epsilon against float precision mismatch with PhysX broadphase.
            const float pad = 0.05f;
            Vector3 padVec = new Vector3(pad, pad, pad);
            boundsMin -= padVec;
            boundsMax += padVec;
            return AabbResult.Ok;
        }

        /// <summary>
        /// Stateless, read-only query that returns true if any active indexed foliage collider's
        /// conservative 3D AABB intersects the sphere (center, radius), or if query parameters exceed
        /// safe bounds (fail-safe). Returning false guarantees that no indexed static foliage collider
        /// can intersect the sphere.
        /// </summary>
        internal bool HasPotentialOverlap(Vector3 center, float radius)
        {
            if (_entries.Length == 0)
                return false;

            if (!IsFinite(center) || float.IsNaN(radius) || float.IsInfinity(radius) || radius < 0f
             || center.x - radius < -MaxSafeCoord || center.x + radius > MaxSafeCoord
             || center.z - radius < -MaxSafeCoord || center.z + radius > MaxSafeCoord)
            {
                return true; // Fail-safe to PhysX on extreme/invalid coordinates
            }

            if (center.x + radius < _worldMinX || center.x - radius > _worldMaxX
             || center.y + radius < _worldMinY || center.y - radius > _worldMaxY
             || center.z + radius < _worldMinZ || center.z - radius > _worldMaxZ)
            {
                return false;
            }

            int minCx = Mathf.FloorToInt((center.x - radius) * InvCellSize);
            int maxCx = Mathf.FloorToInt((center.x + radius) * InvCellSize);
            int minCz = Mathf.FloorToInt((center.z - radius) * InvCellSize);
            int maxCz = Mathf.FloorToInt((center.z + radius) * InvCellSize);

            long spanX = (long)maxCx - (long)minCx + 1L;
            long spanZ = (long)maxCz - (long)minCz + 1L;
            if (spanX <= 0 || spanZ <= 0 || spanX > MaxQueryCellsPerAxis || spanZ > MaxQueryCellsPerAxis)
            {
                return true; // Fail-safe to PhysX if radius covers an unexpectedly wide cell span
            }

            float radiusSq = radius * radius;
            int hitTriggersState = -1; // -1: unknown, 0: false, 1: true

            for (int cx = minCx; cx <= maxCx; cx++)
            {
                for (int cz = minCz; cz <= maxCz; cz++)
                {
                    long key = PackCellKey(cx, cz);
                    int slot = HashKey(key, _bucketMask);
                    while (true)
                    {
                        CellBucket bucket = _buckets[slot];
                        if (bucket.count == 0)
                            break;
                        if (bucket.key == key)
                        {
                            int end = bucket.start + bucket.count;
                            for (int i = bucket.start; i < end; i++)
                            {
                                int entryIdx = _cellEntries[i];
                                if (PotentiallyMatches(ref _entries[entryIdx], center, radiusSq, ref hitTriggersState))
                                    return true;
                            }
                            break;
                        }
                        slot = (slot + 1) & _bucketMask;
                    }
                }
            }

            for (int i = 0; i < _oversizedEntries.Length; i++)
            {
                int entryIdx = _oversizedEntries[i];
                if (PotentiallyMatches(ref _entries[entryIdx], center, radiusSq, ref hitTriggersState))
                    return true;
            }

            return false;
        }

        private bool PotentiallyMatches(ref BroadphaseEntry e, Vector3 center, float radiusSq, ref int hitTriggersState)
        {
            if (SqrDistPointToAabb(center, e.boundsMin, e.boundsMax) > radiusSq)
                return false;

            Collider c = e.collider;
            if (c == null || !c.enabled)
                return false;
            GameObject go = c.gameObject;
            if (!go.activeInHierarchy)
                return false;
            if (hitTriggersState < 0)
                hitTriggersState = Physics.queriesHitTriggers ? 1 : 0;
            if (hitTriggersState == 0 && c.isTrigger)
                return false;
            if ((_layerMask & (1 << go.layer)) == 0)
                return false;

            return true;
        }

        /// <summary>
        /// Unconditional upper bound on ||A||_2 = sqrt(lambda_max(A^T A)) via Gershgorin's circle theorem
        /// on the symmetric Gram matrix G = A^T A:
        ///   lambda_max(G) <= max_i sum_j |G_ij| = ||G||_inf.
        /// Exact max-axis length when columns are orthogonal, and strictly conservative for any shear
        /// (including weak shear) with zero magic orthogonality threshold.
        /// </summary>
        private static float ComputeConservativeStretchBound(Matrix4x4 m)
        {
            Vector3 ax = m.MultiplyVector(Vector3.right);
            Vector3 ay = m.MultiplyVector(Vector3.up);
            Vector3 az = m.MultiplyVector(Vector3.forward);

            float d01 = Mathf.Abs(Vector3.Dot(ax, ay));
            float d02 = Mathf.Abs(Vector3.Dot(ax, az));
            float d12 = Mathf.Abs(Vector3.Dot(ay, az));

            float row0 = ax.sqrMagnitude + d01 + d02;
            float row1 = ay.sqrMagnitude + d01 + d12;
            float row2 = az.sqrMagnitude + d02 + d12;

            return Mathf.Sqrt(Mathf.Max(row0, Mathf.Max(row1, row2))) * 1.0001f;
        }

        private static Bounds TransformLocalBox(Vector3 localCenter, Vector3 localHalfExtents, Matrix4x4 m)
        {
            Vector3 c = m.MultiplyPoint3x4(localCenter);
            Vector3 ax = m.MultiplyVector(new Vector3(localHalfExtents.x, 0f, 0f));
            Vector3 ay = m.MultiplyVector(new Vector3(0f, localHalfExtents.y, 0f));
            Vector3 az = m.MultiplyVector(new Vector3(0f, 0f, localHalfExtents.z));
            Vector3 worldExt = new Vector3(
                Mathf.Abs(ax.x) + Mathf.Abs(ay.x) + Mathf.Abs(az.x),
                Mathf.Abs(ax.y) + Mathf.Abs(ay.y) + Mathf.Abs(az.y),
                Mathf.Abs(ax.z) + Mathf.Abs(ay.z) + Mathf.Abs(az.z));
            return new Bounds(c, worldExt * 2f);
        }

        private static float SqrDistPointToAabb(Vector3 p, Vector3 min, Vector3 max)
        {
            float dx = p.x < min.x ? min.x - p.x : (p.x > max.x ? p.x - max.x : 0f);
            float dy = p.y < min.y ? min.y - p.y : (p.y > max.y ? p.y - max.y : 0f);
            float dz = p.z < min.z ? min.z - p.z : (p.z > max.z ? p.z - max.z : 0f);
            return dx * dx + dy * dy + dz * dz;
        }

        private static bool IsFinite(Vector3 v)
        {
            return !float.IsNaN(v.x) && !float.IsInfinity(v.x)
                && !float.IsNaN(v.y) && !float.IsInfinity(v.y)
                && !float.IsNaN(v.z) && !float.IsInfinity(v.z);
        }

        private static long PackCellKey(int cx, int cz) => ((long)cx << 32) | (uint)cz;

        private static int HashKey(long key, int mask)
        {
            ulong h = (ulong)key;
            h ^= h >> 33;
            h *= 0xff51afd7ed558ccdUL;
            h ^= h >> 33;
            return (int)(h & (ulong)mask);
        }
    }
}
