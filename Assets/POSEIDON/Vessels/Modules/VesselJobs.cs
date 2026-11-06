using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using Unity.Physics;
using DeepWater.Sea.Core;

namespace POSEIDON.Vessels
{
    /// <summary>
    /// Sea loads per probe, using Sea State's probe model unchanged. Each probe writes only its own
    /// slot and reads nothing another probe writes, so the result does not depend on which worker ran
    /// which index. That is what lets a parallel job stay deterministic.
    /// </summary>
    [BurstCompile(FloatMode = FloatMode.Deterministic, CompileSynchronously = true)]
    public struct VesselProbeJob : IJobParallelFor
    {
        [ReadOnly] public NativeArray<SeaComponentGroup> Groups;
        public int GroupCount;
        public float SeaLevel;
        public int InverseIterations;
        public float WaterDensity;
        public float Gravity;

        [ReadOnly] public NativeArray<BuoyancyProbe> Probes;
        [ReadOnly] public NativeArray<int> ProbeVessel;
        [ReadOnly] public NativeArray<VesselState> States;
        [ReadOnly] public NativeArray<VesselHull> Hulls;

        /// <summary>c0 = force (world), c1 = torque about the centre of mass (world).</summary>
        [WriteOnly] public NativeArray<float3x2> Output;

        public void Execute(int i)
        {
            int vessel = ProbeVessel[i];
            VesselState s = States[vessel];
            BuoyancyProbe probe = Probes[i];

            float3 centre = s.Position + math.mul(s.Rotation, probe.LocalPosition);
            float2 x0 = SeaFieldPacked.InverseHorizontal(Groups, GroupCount, centre.xz, InverseIterations);
            SeaFieldPacked.Evaluate(Groups, GroupCount, x0, out float height, out float3 waterVelocity, out _, out _);
            float surfaceY = SeaLevel + height;

            float submerged = BuoyancyModel.SubmergedHeight(surfaceY, centre.y, probe.HeightM);
            if (submerged <= 0f)
            {
                Output[i] = default;
                return;
            }

            float3 up = math.mul(s.Rotation, new float3(0f, 1f, 0f));
            float3 apply = BuoyancyModel.SubmergedCentroid(centre, up, submerged, probe.HeightM);
            float3 arm = apply - s.Position;
            float3 pointVelocity = s.LinearVelocity + math.cross(s.AngularVelocity, arm);
            float3 force = BuoyancyModel.ProbeForce(probe, Hulls[vessel].Damping, WaterDensity, Gravity, surfaceY,
                centre, pointVelocity, waterVelocity, s.Rotation);
            Output[i] = new float3x2(force, math.cross(arm, force));
        }
    }

    /// <summary>
    /// One tick for every hull, on one thread in a fixed order: loads to velocities, contacts on those
    /// velocities, then velocities to poses.
    ///
    /// The contact rule is our own sequential impulse solver, not Unity Physics' solver. Unity Physics'
    /// MotionVelocity holds one inverse mass per body, so its solver could not see that a ship is
    /// heavier to heave than to surge, and the direction-correct added mass is why the spike chose
    /// this integrator. Here an impulse changes velocity through the same per-axis masses the wave
    /// loads use. Unity Physics still answers the geometry: how far apart two boxes are, and where.
    /// </summary>
    [BurstCompile(FloatMode = FloatMode.Deterministic, CompileSynchronously = true)]
    public struct VesselStepJob : IJob
    {
        public NativeArray<VesselState> States;
        [ReadOnly] public NativeArray<VesselHull> Hulls;
        [ReadOnly] public NativeArray<VesselDrive> Drives;
        [ReadOnly] public NativeArray<BlobAssetReference<Collider>> Colliders;
        [ReadOnly] public NativeArray<float3x2> ProbeLoads;
        /// <summary>One byte per pair: pushing on the previous tick. Read and rewritten here.</summary>
        public NativeArray<byte> PairTouching;
        public NativeArray<ContactStats> Stats;
        public ContactSettings Contact;
        public float Dt;
        public float Gravity;
        public long Tick;

        private struct ContactPoint
        {
            public int I, J, Pair;
            public float3 ArmI, ArmJ, Normal, Tangent1, Tangent2;
            public float MassNormal, MassTangent1, MassTangent2;
            public float TargetNormalSpeed;
            public float ImpulseNormal, ImpulseTangent1, ImpulseTangent2;
        }

        public void Execute()
        {
            int n = States.Length;
            ApplyLoads(n);

            int pairCount = n * (n - 1) / 2;
            if (pairCount > 0)
            {
                var contacts = new NativeArray<ContactPoint>(pairCount, Allocator.Temp);
                ContactStats stats = Stats[0];
                int contactCount = FindContacts(n, contacts, ref stats);
                Solve(contacts, contactCount);
                Finish(contacts, contactCount, pairCount, ref stats);
                Stats[0] = stats;
                contacts.Dispose();
            }

            Integrate(n);
        }

        private void ApplyLoads(int n)
        {
            for (int v = 0; v < n; v++)
            {
                VesselHull hull = Hulls[v];
                VesselState s = States[v];
                VesselDrive drive = Drives[v];
                quaternion q = s.Rotation, qi = math.conjugate(q);

                // Sum in probe order: a fixed order, so rounding is the same every run.
                float3 force = new float3(0f, -hull.MassKg * Gravity, 0f);
                float3 torque = float3.zero;
                for (int i = hull.ProbeStart; i < hull.ProbeStart + hull.ProbeCount; i++)
                {
                    force += ProbeLoads[i].c0;
                    torque += ProbeLoads[i].c1;
                }

                // Thrust along the bow through the centre of mass; rudder as a plain yaw moment.
                force += math.mul(q, new float3(0f, 0f, drive.Throttle * hull.MaxThrustN));
                torque += math.mul(q, new float3(0f, drive.Rudder * hull.MaxYawMomentNm, 0f));

                // Forces work per body axis, because added mass differs per body axis.
                float3 vBody = math.mul(qi, s.LinearVelocity) + math.mul(qi, force) / hull.EffectiveMass * Dt;
                s.LinearVelocity = math.mul(q, vBody);

                // Euler's equations in body axes, with the gyroscopic term w x (I w).
                float3 wBody = math.mul(qi, s.AngularVelocity);
                float3 wDot = (math.mul(qi, torque) - math.cross(wBody, hull.EffectiveInertia * wBody)) / hull.EffectiveInertia;
                s.AngularVelocity = math.mul(q, wBody + wDot * Dt);

                States[v] = s;
            }
        }

        private int FindContacts(int n, NativeArray<ContactPoint> contacts, ref ContactStats stats)
        {
            int count = 0, pair = 0;
            for (int i = 0; i < n; i++)
            for (int j = i + 1; j < n; j++, pair++)
            {
                VesselState si = States[i], sj = States[j];
                VesselHull hi = Hulls[i], hj = Hulls[j];

                // A sphere test skips the query for hulls nowhere near each other. Unity Physics'
                // broadphase is not used: it costs more than this does at sandbox scale.
                float reach = hi.BoundRadiusM + hj.BoundRadiusM + Contact.SpeculativeBandM;
                if (math.lengthsq(sj.Position - si.Position) > reach * reach) continue;

                var ti = new RigidTransform(si.Rotation, si.Position);
                var tj = new RigidTransform(sj.Rotation, sj.Position);
                var input = new ColliderDistanceInput(Colliders[j], Contact.SpeculativeBandM, math.mul(math.inverse(ti), tj));
                if (!Colliders[i].Value.CalculateDistance(input, out DistanceHit hit)) continue;

                float3 point = math.transform(ti, hit.Position);
                float3 normal = math.rotate(ti.rot, hit.SurfaceNormal);

                // Normal from i toward j. Checked against the box centres, so a misread sign in the
                // query cannot pull two hulls together.
                float3 centreI = si.Position + math.mul(si.Rotation, hi.BoxCentreFromCom);
                float3 centreJ = sj.Position + math.mul(sj.Rotation, hj.BoxCentreFromCom);
                if (math.dot(normal, centreJ - centreI) < 0f) normal = -normal;

                stats.MaxOverlapM = math.max(stats.MaxOverlapM, -hit.Distance);

                contacts[count++] = Prepare(i, j, pair, si, sj, hi, hj, point, normal, hit.Distance);
            }
            return count;
        }

        private ContactPoint Prepare(int i, int j, int pair, in VesselState si, in VesselState sj, in VesselHull hi, in VesselHull hj,
            float3 point, float3 normal, float distance)
        {
            var c = new ContactPoint { I = i, J = j, Pair = pair, Normal = normal };
            c.ArmI = point - si.Position;
            c.ArmJ = point - sj.Position;

            // Any two directions across the normal will do; choose from the axis least like the normal.
            float3 helper = math.abs(normal.y) < 0.9f ? new float3(0f, 1f, 0f) : new float3(1f, 0f, 0f);
            c.Tangent1 = math.normalize(math.cross(normal, helper));
            c.Tangent2 = math.cross(normal, c.Tangent1);

            c.MassNormal = 1f / InverseEffectiveMass(si, sj, hi, hj, c.ArmI, c.ArmJ, normal);
            c.MassTangent1 = 1f / InverseEffectiveMass(si, sj, hi, hj, c.ArmI, c.ArmJ, c.Tangent1);
            c.MassTangent2 = 1f / InverseEffectiveMass(si, sj, hi, hj, c.ArmI, c.ArmJ, c.Tangent2);

            float closing = math.dot(PointVelocity(sj, c.ArmJ) - PointVelocity(si, c.ArmI), normal);

            if (distance >= 0f)
            {
                // Speculative: they may close the gap this tick but no more, so they arrive touching
                // rather than overlapped. That is what keeps the overlap small at any speed under
                // band / dt.
                c.TargetNormalSpeed = -distance / Dt;
            }
            else
            {
                float excess = math.max(0f, -distance - Contact.SlopM);
                c.TargetNormalSpeed = math.min(Contact.OverlapCorrectionPerTick * excess / Dt, Contact.MaxCorrectionSpeedMs);
            }

            // A real hit also bounces: separate at a share of the closing speed. Only when this tick
            // would actually reach contact, and only above a speed, so resting hulls stay at rest.
            bool reaches = distance + closing * Dt <= 0f;
            if (reaches && closing < -Contact.RestitutionMinSpeedMs)
                c.TargetNormalSpeed = math.max(c.TargetNormalSpeed, -Contact.Restitution * closing);

            return c;
        }

        private void Solve(NativeArray<ContactPoint> contacts, int count)
        {
            for (int iteration = 0; iteration < Contact.SolverIterations; iteration++)
            for (int k = 0; k < count; k++)
            {
                ContactPoint c = contacts[k];
                VesselState si = States[c.I], sj = States[c.J];
                VesselHull hi = Hulls[c.I], hj = Hulls[c.J];

                // Normal first: push only, never pull. Keeping a running total lets a later iteration
                // take back what an earlier one overdid, but never below zero.
                float speed = math.dot(PointVelocity(sj, c.ArmJ) - PointVelocity(si, c.ArmI), c.Normal);
                float total = math.max(0f, c.ImpulseNormal + c.MassNormal * (c.TargetNormalSpeed - speed));
                ApplyPair(ref si, ref sj, hi, hj, c.ArmI, c.ArmJ, (total - c.ImpulseNormal) * c.Normal);
                c.ImpulseNormal = total;

                // Then friction, limited by the push (Coulomb).
                float limit = Contact.Friction * c.ImpulseNormal;
                speed = math.dot(PointVelocity(sj, c.ArmJ) - PointVelocity(si, c.ArmI), c.Tangent1);
                total = math.clamp(c.ImpulseTangent1 - c.MassTangent1 * speed, -limit, limit);
                ApplyPair(ref si, ref sj, hi, hj, c.ArmI, c.ArmJ, (total - c.ImpulseTangent1) * c.Tangent1);
                c.ImpulseTangent1 = total;

                speed = math.dot(PointVelocity(sj, c.ArmJ) - PointVelocity(si, c.ArmI), c.Tangent2);
                total = math.clamp(c.ImpulseTangent2 - c.MassTangent2 * speed, -limit, limit);
                ApplyPair(ref si, ref sj, hi, hj, c.ArmI, c.ArmJ, (total - c.ImpulseTangent2) * c.Tangent2);
                c.ImpulseTangent2 = total;

                States[c.I] = si;
                States[c.J] = sj;
                contacts[k] = c;
            }
        }

        private void Finish(NativeArray<ContactPoint> contacts, int count, int pairCount, ref ContactStats stats)
        {
            var pushing = new NativeArray<byte>(pairCount, Allocator.Temp);
            bool any = false;
            for (int k = 0; k < count; k++)
            {
                ContactPoint c = contacts[k];
                if (c.ImpulseNormal <= 0f) continue;
                any = true;
                pushing[c.Pair] = 1;
                stats.MaxImpulseNs = math.max(stats.MaxImpulseNs, c.ImpulseNormal);
                if (PairTouching[c.Pair] == 0) stats.Episodes++;
            }
            if (any)
            {
                stats.ContactTicks++;
                if (stats.FirstContactTick < 0) stats.FirstContactTick = Tick;
            }
            PairTouching.CopyFrom(pushing);
            pushing.Dispose();
        }

        private void Integrate(int n)
        {
            for (int v = 0; v < n; v++)
            {
                VesselState s = States[v];
                s.Position += s.LinearVelocity * Dt;
                quaternion spin = new quaternion(new float4(s.AngularVelocity * (0.5f * Dt), 0f));
                s.Rotation = math.normalize(new quaternion(s.Rotation.value + math.mul(spin, s.Rotation).value));
                States[v] = s;
            }
        }

        private static float3 PointVelocity(in VesselState s, float3 arm)
            => s.LinearVelocity + math.cross(s.AngularVelocity, arm);

        /// <summary>
        /// How much a unit impulse along <paramref name="direction"/> changes the two points' relative
        /// speed along it. Everything goes through body axes, where mass and inertia are diagonal.
        /// </summary>
        private static float InverseEffectiveMass(in VesselState si, in VesselState sj, in VesselHull hi, in VesselHull hj,
            float3 armI, float3 armJ, float3 direction)
            => InverseMassOf(si, hi, armI, direction) + InverseMassOf(sj, hj, armJ, direction);

        private static float InverseMassOf(in VesselState s, in VesselHull h, float3 arm, float3 direction)
        {
            quaternion qi = math.conjugate(s.Rotation);
            float3 dBody = math.mul(qi, direction);
            float3 tBody = math.mul(qi, math.cross(arm, direction));
            return math.csum(dBody * dBody / h.EffectiveMass) + math.csum(tBody * tBody / h.EffectiveInertia);
        }

        /// <summary>Equal and opposite impulse: +impulse on j, -impulse on i.</summary>
        private static void ApplyPair(ref VesselState si, ref VesselState sj, in VesselHull hi, in VesselHull hj,
            float3 armI, float3 armJ, float3 impulse)
        {
            ApplyImpulse(ref si, hi, armI, -impulse);
            ApplyImpulse(ref sj, hj, armJ, impulse);
        }

        private static void ApplyImpulse(ref VesselState s, in VesselHull h, float3 arm, float3 impulse)
        {
            quaternion q = s.Rotation, qi = math.conjugate(q);
            s.LinearVelocity += math.mul(q, math.mul(qi, impulse) / h.EffectiveMass);
            s.AngularVelocity += math.mul(q, math.mul(qi, math.cross(arm, impulse)) / h.EffectiveInertia);
        }
    }
}
