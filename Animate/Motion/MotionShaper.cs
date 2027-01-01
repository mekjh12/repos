using OpenGL;
using System;
using System.Collections.Generic;
using ZetaExt;

namespace Animate
{
    /// <summary>
    /// # 모션 다듬기 (MotionShaper)
    /// 불러온 모션을 게임에 쓰기 좋게 바꾼다. 불러올 때 한 번만 부른다
    ///
    /// | 함수 | 하는 일 |
    /// |---|---|
    /// | `MakeInPlace` | 앞으로 가거나 도는 만큼을 빼서 제자리에서 움직이게 한다 |
    /// | `PutOnGround` | 엉덩이 높이를 맞춰 발이 땅에 묻히거나 뜨지 않게 한다 |
    /// | `Mix` | 두 모션을 발의 박자를 맞춰 섞은 모션을 만든다. 돌기 모션이 너무 굽을 때 걷기를 섞어 편다 |
    /// | `Mirror` | 좌우를 뒤집은 모션을 만든다. 오른쪽 돌기로 왼쪽 돌기를 만든다 |
    ///
    /// ---
    /// > 실제로 나아가고 도는 것은 물리가 한다. 모션에 이동이 들어 있으면 두 번 움직이고, 되풀이할 때마다 제자리로 튄다
    /// > 뼈의 왼쪽과 오른쪽은 이름으로 안다 (`L_`, `_L`, `Left` 와 `R_`, `_R`, `Right`)
    /// </summary>
    public static class MotionShaper
    {
        private const float MIN_AXIS_LENGTH = 1.0e-6f;      // 축이 이보다 짧으면 방향이 없다고 본다
        private const float MAX_GROUND_SHIFT = 0.25f;       // 발을 붙이려고 올리거나 내리는 한도 (m). 넘으면 눕거나 뛰는 모션으로 보고 그대로 둔다

        private static readonly string[] FOOT_BONES = { "mixamorig_LeftFoot", "mixamorig_LeftToeBase", "mixamorig_RightFoot", "mixamorig_RightToeBase" };    // 땅에 닿는지 보는 뼈
        private static readonly string[] LEFT_MARKS = { "L_", "_L", "Left" };       // 왼쪽 뼈의 이름 표시 (앞, 뒤, 가운데)
        private static readonly string[] RIGHT_MARKS = { "R_", "_R", "Right" };     // 오른쪽 뼈의 이름 표시 (순서가 왼쪽과 같다)

        /// <summary>
        /// 엉덩이 뼈의 수평 이동과 도는 것을 뺀다. 위아래 움직임과 몸의 흔들림은 남긴다.
        /// - 처음과 끝의 방향이 다르면 고르게 돈 것으로 보고 그만큼 뺀다
        /// </summary>
        /// <param name="rig">모션을 쓸 리그</param>
        /// <param name="motion">고칠 모션 (바로 고친다)</param>
        /// <param name="hipBoneName">엉덩이 뼈 이름</param>
        /// <returns>모션이 초당 돌던 각도 (도, 왼쪽이 양수). 돌지 않으면 0</returns>
        public static float MakeInPlace(AnimRig rig, Motion motion, string hipBoneName)
        {
            Bone hip = rig.Armature[hipBoneName];
            KeyFrame first = motion.FirstKeyFrame, last = motion.LastKeyFrame;
            if (hip == null || first == null || !first.ContainsKey(hipBoneName) || last.TimeStamp <= first.TimeStamp) return 0.0f;

            Matrix4x4f bind = hip.BoneMatrixSet.LocalBindTransform;
            float bindYaw = GetYaw(bind);
            float startYaw = GetYaw(first[hipBoneName].LocalTransform);
            float turn = WrapAngle(GetYaw(last[hipBoneName].LocalTransform) - startYaw);
            float length = last.TimeStamp - first.TimeStamp;

            foreach (KeyFrame frame in motion.Keyframes.Values)
            {
                if (!frame.ContainsKey(hipBoneName)) continue;

                BoneTransform hipPose = frame[hipBoneName];
                float yaw = startYaw + turn * (frame.TimeStamp - first.TimeStamp) / length;
                ZetaExt.Quaternion back = new ZetaExt.Quaternion(Vertex3f.UnitZ, bindYaw - yaw);
                Vertex3f position = new Vertex3f(bind.Position.x, bind.Position.y, hipPose.Position.z);
                frame[hipBoneName] = new BoneTransform(position, back * hipPose.Rotation, hipPose.Scaling);
            }
            return turn / length;
        }

        /// <summary>
        /// 모션에서 발이 가장 낮을 때의 높이가 서 있을 때(바인드 자세)와 같아지도록 엉덩이를 올리거나 내린다.
        /// - 모션을 만든 몸과 게임의 몸은 다리 길이가 달라서, 그대로 쓰면 발이 땅에 묻히거나 뜬다
        /// - 모션 전체를 같은 만큼 옮기므로 뛰어오르는 움직임은 남는다
        /// - 발 뼈의 이름이 없는 뼈대(당나귀 등)는 그대로 둔다
        /// </summary>
        /// <param name="rig">모션을 쓸 리그</param>
        /// <param name="motion">고칠 모션 (바로 고친다)</param>
        /// <returns>올린 높이 (m, 내렸으면 음수). 고치지 않았으면 0</returns>
        public static float PutOnGround(AnimRig rig, Motion motion)
        {
            // 부모가 먼저 나오는 순서의 뼈
            List<Bone> bones = new List<Bone>(rig.Armature.RootBone.ToBFSList());
            Bone hip = bones.Find(bone => bone.IsHipBone);
            if (hip == null || hip.Parent == null) return 0.0f;

            // 바인드 자세의 발 높이
            Dictionary<string, Matrix4x4f> world = new Dictionary<string, Matrix4x4f>();
            ToWorld(bones, null, world);
            Matrix4x4f toHipParent = world[hip.Parent.Name].Inversed();
            Dictionary<string, float> bindHeights = new Dictionary<string, float>();
            foreach (string name in FOOT_BONES)
            {
                if (world.ContainsKey(name)) bindHeights[name] = world[name].Position.z;
            }
            if (bindHeights.Count == 0) return 0.0f;

            // 모션 전체에서 발이 바인드 자세보다 가장 많이 내려간 만큼
            float lowest = float.MaxValue;
            foreach (KeyFrame frame in motion.Keyframes.Values)
            {
                ToWorld(bones, frame, world);
                foreach (KeyValuePair<string, float> pair in bindHeights)
                {
                    lowest = Math.Min(lowest, world[pair.Key].Position.z - pair.Value);
                }
            }
            float shift = -lowest;
            if (Math.Abs(shift) > MAX_GROUND_SHIFT) return 0.0f;     // 키프레임이 없으면 여기에 걸린다

            // 위아래 방향을 엉덩이의 부모 공간으로 바꿔 모든 키프레임에 더한다
            Vertex3f move = toHipParent.Multiply(new Vertex3f(0.0f, 0.0f, shift)) - toHipParent.Multiply(new Vertex3f(0.0f, 0.0f, 0.0f));
            foreach (KeyFrame frame in motion.Keyframes.Values)
            {
                if (!frame.ContainsKey(hip.Name)) continue;

                BoneTransform pose = frame[hip.Name];
                frame[hip.Name] = pose.WithPosition(pose.Position + move);
            }
            return shift;
        }

        /// <summary>
        /// 두 모션을 섞은 모션을 만든다. 길이와 박자는 바탕 모션을 따른다.
        /// - 한쪽에 없는 뼈는 바인드 자세로 본다
        /// </summary>
        /// <param name="rig">모션을 쓸 리그</param>
        /// <param name="source">바탕 모션</param>
        /// <param name="other">섞을 모션</param>
        /// <param name="weight">섞을 모션의 비율 (0 ~ 1)</param>
        /// <param name="stepOffset">섞을 모션의 발 박자에서 바탕 모션의 발 박자를 뺀 값 (한 바퀴의 비율)</param>
        /// <param name="name">새 모션의 이름</param>
        /// <returns>새 모션</returns>
        public static Motion Mix(AnimRig rig, Motion source, Motion other, float weight, float stepOffset, string name)
        {
            Dictionary<string, Matrix4x4f> pose = new Dictionary<string, Matrix4x4f>();
            Motion result = new Motion(name, source.PeriodTime) { Speed = source.Speed };

            foreach (KeyFrame frame in source.Keyframes.Values)
            {
                float phase = frame.TimeStamp / source.PeriodTime + stepOffset;
                other.InterpolatePoseAtTime((phase - (float)Math.Floor(phase)) * other.PeriodTime, ref pose);

                KeyFrame mixed = new KeyFrame(frame.TimeStamp);
                foreach (Bone bone in rig.Armature.RootBone.ToBFSList())
                {
                    Matrix4x4f transform;
                    bool isInSource = frame.ContainsKey(bone.Name);
                    bool isInOther = pose.TryGetValue(bone.Name, out transform);
                    if (!isInSource && !isInOther) continue;

                    BoneTransform bind = ToBoneTransform(bone.BoneMatrixSet.LocalBindTransform);
                    mixed.AddBoneTransform(bone.Name, BoneTransform.InterpolateSlerp(
                        isInSource ? frame[bone.Name] : bind, isInOther ? ToBoneTransform(transform) : bind, weight));
                }
                result.AddKeyFrame(mixed);
            }
            return result;
        }

        /// <summary>
        /// 좌우를 뒤집은 모션을 만든다. 몸이 앞뒤 축을 두고 좌우로 같은 모양이어야 한다.
        /// - 바탕 모션에 없는 뼈(물건을 붙이는 뼈 등)는 새 모션에도 넣지 않는다
        /// - 왼발과 오른발이 바뀌므로, 걷는 모션이면 발 박자가 반 바퀴 달라진다
        /// </summary>
        /// <param name="rig">모션을 쓸 리그</param>
        /// <param name="source">바탕이 되는 모션</param>
        /// <param name="name">새 모션의 이름</param>
        /// <returns>새 모션</returns>
        public static Motion Mirror(AnimRig rig, Motion source, string name)
        {
            // 부모가 먼저 나오는 순서의 뼈와, 뼈마다 반대쪽 뼈의 번호
            List<Bone> bones = new List<Bone>(rig.Armature.RootBone.ToBFSList());
            Dictionary<string, int> indices = new Dictionary<string, int>();
            for (int i = 0; i < bones.Count; i++) indices[bones[i].Name] = i;

            int[] parents = new int[bones.Count];
            int[] others = new int[bones.Count];
            bool[] isMoving = new bool[bones.Count];
            HashSet<string> sourceNames = new HashSet<string>(source.ExtractBoneName());
            for (int i = 0; i < bones.Count; i++)
            {
                int index;
                parents[i] = bones[i].Parent != null && indices.TryGetValue(bones[i].Parent.Name, out index) ? index : -1;
                others[i] = indices.TryGetValue(GetOtherSide(bones[i].Name), out index) ? index : i;
                isMoving[i] = sourceNames.Contains(bones[others[i]].Name);
            }

            Matrix4x4f flip = Matrix4x4f.Scaled(-1.0f, 1.0f, 1.0f);
            Matrix4x4f[] skins = new Matrix4x4f[bones.Count];       // 바인드 자세에서 지금 자세로 가는 변환 (캐릭터 공간)
            Matrix4x4f[] roots = new Matrix4x4f[bones.Count];       // 캐릭터 공간의 뼈
            Motion result = new Motion(name, source.PeriodTime) { Speed = source.Speed };

            foreach (KeyFrame frame in source.Keyframes.Values)
            {
                for (int i = 0; i < bones.Count; i++)
                {
                    Matrix4x4f local = frame.ContainsKey(bones[i].Name) ? frame[bones[i].Name].LocalTransform : bones[i].BoneMatrixSet.LocalBindTransform;
                    roots[i] = parents[i] < 0 ? local : roots[parents[i]] * local;
                    skins[i] = roots[i] * bones[i].BoneMatrixSet.InverseBindPoseTransform;
                }

                // 반대쪽 뼈의 움직임을 거울에 비춰 쓴다
                KeyFrame mirrored = new KeyFrame(frame.TimeStamp);
                for (int i = 0; i < bones.Count; i++)
                {
                    Matrix4x4f bind = bones[i].BoneMatrixSet.InverseBindPoseTransform.Inversed();
                    roots[i] = flip * skins[others[i]] * flip * bind;
                    if (parents[i] < 0 || !isMoving[i]) continue;       // 뿌리(`Armature`)와 움직이지 않는 뼈는 바인드 자세를 쓴다

                    mirrored.AddBoneTransform(bones[i].Name, ToBoneTransform(roots[parents[i]].Inversed() * roots[i]));
                }
                result.AddKeyFrame(mirrored);
            }
            return result;
        }

        /// <summary>자세의 뼈를 캐릭터 공간으로 바꾼다. 자세에 없는 뼈와 `frame` 이 null 일 때는 바인드 자세를 쓴다.</summary>
        private static void ToWorld(List<Bone> bones, KeyFrame frame, Dictionary<string, Matrix4x4f> world)
        {
            foreach (Bone bone in bones)
            {
                Matrix4x4f local = frame != null && frame.ContainsKey(bone.Name) ? frame[bone.Name].LocalTransform : bone.BoneMatrixSet.LocalBindTransform;
                world[bone.Name] = bone.Parent == null ? local : world[bone.Parent.Name] * local;
            }
        }

        /// <summary>뼈의 앞뒤 축이 위에서 보아 향하는 각도 (도). 가장 누운 축을 쓴다.</summary>
        private static float GetYaw(Matrix4x4f transform)
        {
            Vertex3f axis = new Vertex3f(transform[0, 0], transform[0, 1], transform[0, 2]).Normalized;
            if (axis.x * axis.x + axis.y * axis.y < 0.5f)
            {
                // 첫째 축이 서 있는 뼈대는 둘째 축을 쓴다
                axis = new Vertex3f(transform[1, 0], transform[1, 1], transform[1, 2]).Normalized;
            }
            return (float)(Math.Atan2(axis.y, axis.x) * 180.0 / Math.PI);
        }

        /// <summary>각도를 -180 ~ 180 으로 되돌린다.</summary>
        private static float WrapAngle(float degree)
        {
            return degree - 360.0f * (float)Math.Floor((degree + 180.0f) / 360.0f);
        }

        /// <summary>왼쪽 뼈의 이름은 오른쪽으로, 오른쪽은 왼쪽으로 바꾼다. 가운데 뼈는 그대로이다.</summary>
        private static string GetOtherSide(string name)
        {
            string swapped = Swap(name, LEFT_MARKS, RIGHT_MARKS);
            return swapped != name ? swapped : Swap(name, RIGHT_MARKS, LEFT_MARKS);
        }

        /// <summary>이름의 앞, 뒤, 가운데에서 표시를 찾아 바꾼다.</summary>
        private static string Swap(string name, string[] from, string[] to)
        {
            if (name.StartsWith(from[0], StringComparison.Ordinal)) return to[0] + name.Substring(from[0].Length);
            if (name.EndsWith(from[1], StringComparison.Ordinal)) return name.Substring(0, name.Length - from[1].Length) + to[1];
            return name.Contains(from[2]) ? name.Replace(from[2], to[2]) : name;
        }

        /// <summary>행렬을 위치, 회전, 크기로 나눈다.</summary>
        private static BoneTransform ToBoneTransform(Matrix4x4f transform)
        {
            float sx = transform.Column0.xyz().Length();
            float sy = transform.Column1.xyz().Length();
            float sz = transform.Column2.xyz().Length();
            if (sx < MIN_AXIS_LENGTH || sy < MIN_AXIS_LENGTH || sz < MIN_AXIS_LENGTH) return BoneTransform.Identity;

            Vertex3f position = transform.Position;
            transform.NormalizeColumn(0);
            transform.NormalizeColumn(1);
            transform.NormalizeColumn(2);
            ZetaExt.Quaternion rotation = transform.ToQuaternion();
            rotation.Normalize();
            return new BoneTransform(position, rotation, new Vertex3f(sx, sy, sz));
        }
    }
}
