using OpenGL;
using System.Collections.Generic;
using ZetaExt;

namespace Animate
{
    /// <summary>
    /// # 모션의 자세표 (PoseTracks)
    /// 모션의 모든 키프레임을 뼈 번호로 읽는 배열 하나에 펴 놓은 것
    /// > 키프레임은 뼈를 이름으로 찾는다. 사람이 많으면 이름 찾기가 가장 오래 걸려서, 한 번 펴 놓고 번호로 읽는다
    ///
    /// - 만든 뒤에는 바뀌지 않으므로 여러 스레드가 함께 읽어도 된다
    /// - 키프레임이 바뀌면 `IsCurrent` 가 false 가 되고 `Motion.GetTracks` 가 새로 만든다
    /// </summary>
    internal sealed class PoseTracks
    {
        public const int STRIDE = 10;                   // 값 하나의 크기: 자리 3, 회전 4 (x y z w), 크기 3

        private readonly string[] _boneNames;           // 뼈 이름. 배열의 차례이다
        private readonly KeyFrame[] _frames;            // 편 키프레임 (시간 차례)
        private readonly int[] _versions;               // 펼 때의 키프레임 버전
        private readonly float[] _times;                // 키프레임의 시각 (초)
        private readonly float[] _values;               // 키프레임 * 뼈 * `STRIDE`

        /// <summary>뼈의 수</summary>
        public int BoneCount => _boneNames.Length;

        /// <summary>자세표를 만든다</summary>
        /// <param name="frames">시간 차례의 키프레임. 한 개 이상이다</param>
        /// <param name="boneNames">모든 키프레임의 뼈 이름</param>
        public PoseTracks(KeyFrame[] frames, string[] boneNames)
        {
            _boneNames = boneNames;
            _frames = frames;
            _versions = new int[frames.Length];
            _times = new float[frames.Length];
            _values = new float[frames.Length * boneNames.Length * STRIDE];
            for (int f = 0; f < frames.Length; f++)
            {
                _versions[f] = frames[f].Version;
                _times[f] = frames[f].TimeStamp;
                for (int b = 0; b < boneNames.Length; b++) Write(f, b, frames[f][boneNames[b]]);
            }
        }

        /// <summary>펼 때의 키프레임이 그대로인가</summary>
        public bool IsCurrent()
        {
            for (int i = 0; i < _frames.Length; i++)
                if (_frames[i].Version != _versions[i] || _frames[i].TimeStamp != _times[i]) return false;
            return true;
        }

        /// <summary>뼈마다 이 표의 몇째인지 찾는다. 표에 없는 뼈는 -1</summary>
        public int[] FindTracks(Bone[] bones)
        {
            Dictionary<string, int> indices = new Dictionary<string, int>(_boneNames.Length);
            for (int i = 0; i < _boneNames.Length; i++) indices[_boneNames[i]] = i;

            int[] tracks = new int[bones.Length];
            for (int i = 0; i < bones.Length; i++) tracks[i] = indices.TryGetValue(bones[i].Name, out int index) ? index : -1;
            return tracks;
        }

        /// <summary>그 시각의 자세를 읽는다. 표에 없는 뼈(-1)의 자리는 건드리지 않는다.</summary>
        /// <param name="time">시각 (초)</param>
        /// <param name="tracks">`FindTracks` 로 찾은 번호</param>
        /// <param name="pose">`tracks` 와 같은 차례의 로컬 변환</param>
        public unsafe void Sample(float time, int[] tracks, Matrix4x4f[] pose)
        {
            FindFrames(time, out int lower, out int upper, out float weight);
            int frameSize = _boneNames.Length * STRIDE;
            fixed (float* values = _values)
            {
                float* from = values + lower * frameSize;
                float* to = values + upper * frameSize;
                for (int i = 0; i < tracks.Length; i++)
                {
                    int offset = tracks[i] * STRIDE;
                    if (offset >= 0) PoseMath.Interpolate(from + offset, to + offset, weight, out pose[i]);
                }
            }
        }

        private void FindFrames(float time, out int lower, out int upper, out float weight)
        {
            int last = _times.Length - 1;
            weight = 0.0f;
            lower = upper = time <= _times[0] ? 0 : last;
            if (time <= _times[0] || time >= _times[last]) return;

            lower = 0;
            upper = last;
            while (upper - lower > 1)
            {
                int middle = (lower + upper) / 2;
                if (_times[middle] <= time) lower = middle;
                else upper = middle;
            }
            weight = (time - _times[lower]) / (_times[upper] - _times[lower]);
        }

        // 숫자가 아닌 값이 든 자세는 앞 키프레임의 것으로, 없으면 제자리로 바꾼다.
        private void Write(int frame, int bone, BoneTransform pose)
        {
            int index = (frame * _boneNames.Length + bone) * STRIDE;
            ZetaExt.Quaternion turn = pose.Rotation;
            _values[index] = pose.Position.x;
            _values[index + 1] = pose.Position.y;
            _values[index + 2] = pose.Position.z;
            _values[index + 3] = (float)turn.X;
            _values[index + 4] = (float)turn.Y;
            _values[index + 5] = (float)turn.Z;
            _values[index + 6] = (float)turn.W;
            _values[index + 7] = pose.Scaling.x;
            _values[index + 8] = pose.Scaling.y;
            _values[index + 9] = pose.Scaling.z;

            bool isValid = turn.X * turn.X + turn.Y * turn.Y + turn.Z * turn.Z + turn.W * turn.W > 1.0e-8;
            for (int i = 0; i < STRIDE; i++) isValid &= !float.IsNaN(_values[index + i]) && !float.IsInfinity(_values[index + i]);
            if (isValid) return;

            for (int i = 0; i < STRIDE; i++)
                _values[index + i] = frame > 0 ? _values[index - _boneNames.Length * STRIDE + i] : i >= 6 ? 1.0f : 0.0f;
        }
    }
}
