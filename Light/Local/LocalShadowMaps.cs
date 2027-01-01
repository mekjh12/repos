using Common.Abstractions;
using OpenGL;
using System;
using System.Collections.Generic;
using ZetaExt;

namespace Light
{
    /// <summary>
    /// # 점광원과 스폿광의 섀도맵 (LocalShadowMaps)
    /// 가까운 광원 `SLOTS` 개만 그림자를 가진다 (FGED2 8.3)
    ///
    /// - 점광원 : 6면 x 256². 스폿광 : 한 장 x 512²
    /// - 한 번 그린 것은 다시 쓴다. 광원이 움직였거나 집이 바뀐 것만, **한 프레임에 광원 하나**를 다시 그린다
    /// - 캐릭터의 그림자는 가장 가까운 광원 `MOVER_LIGHTS` 개에만, 그려 둔 것을 옮긴 뒤 덧그린다
    /// - 멀어서 자리를 잃는 광원은 그림자가 서서히 옅어진 뒤에 바뀐다
    ///
    /// ---
    /// > 셰이더는 `LocalLight.frag`. 면의 방향(`FACES`)은 셰이더의 `FaceBasis` 와 같아야 한다
    /// ! 움직인 광원의 그림자는 다시 그리기 전까지 **그렸던 자리**에서 잰다
    /// </summary>
    internal sealed class LocalShadowMaps : IDisposable
    {
        private const int COMPARE_REF_TO_TEXTURE = 0x884E;  // GL_COMPARE_REF_TO_TEXTURE
        public const int SLOTS = 8;                         // 그림자를 가지는 광원의 수
        private const int FACES_PER_POINT = 6;              // 점광원의 면 수
        private const int POINT_SIZE = 256;                 // 점광원 한 면의 크기 (텍셀)
        private const int SPOT_SIZE = 512;                  // 스폿광 섀도맵의 크기 (텍셀)
        private const int BORDER = 4;                       // 면의 가장자리에서 필터가 넘지 않게 남기는 텍셀
        private const float NEAR = 0.1f;                    // 광원의 근평면 (m). 셰이더의 SHADOW_NEAR 와 같다
        private const float MAX_DISTANCE = 60f;             // 이보다 먼 광원은 그림자가 없다 (m)
        private const float FADE_BAND = 0.2f;               // 자리를 잃는 거리의 이만큼 앞부터 옅어진다 (비율)
        private const float OUT_OF_VIEW_PENALTY = 1.5f;     // 시야 밖의 광원은 이만큼 먼 것으로 본다
        private const float MOVE_THRESHOLD = 0.03f;         // 이보다 많이 움직이면 다시 그린다 (m)
        private const float MAX_SPOT_TAN = 4f;              // 스폿광 섀도맵이 덮는 반각의 탄젠트의 한계. 셰이더와 같다
        private const int MOVER_LIGHTS = 2;                 // 캐릭터의 그림자를 가지는 광원의 수

        private static readonly Vertex3f[][] FACES =        // 점광원 면의 앞, 오른쪽, 위
        {
            new[] { new Vertex3f(1, 0, 0), new Vertex3f(0, -1, 0), new Vertex3f(0, 0, 1) },
            new[] { new Vertex3f(-1, 0, 0), new Vertex3f(0, 1, 0), new Vertex3f(0, 0, 1) },
            new[] { new Vertex3f(0, 1, 0), new Vertex3f(1, 0, 0), new Vertex3f(0, 0, 1) },
            new[] { new Vertex3f(0, -1, 0), new Vertex3f(-1, 0, 0), new Vertex3f(0, 0, 1) },
            new[] { new Vertex3f(0, 0, 1), new Vertex3f(1, 0, 0), new Vertex3f(0, 1, 0) },
            new[] { new Vertex3f(0, 0, -1), new Vertex3f(1, 0, 0), new Vertex3f(0, -1, 0) },
        };

        private static readonly Comparison<Ranked> BY_SCORE = (a, b) => a.Score.CompareTo(b.Score);     // 가까운 것부터

        /// <summary>거리로 줄을 세운 광원</summary>
        private struct Ranked
        {
            public PointLight Light;            // 광원
            public float Score;                 // 카메라에서의 거리 (m). 시야 밖이면 늘린 값
        }

        /// <summary>그림자 자리 하나. 그려 둔 때의 값을 가진다</summary>
        private sealed class Slot
        {
            public PointLight Light;            // 이 자리를 가진 광원 (null = 빈 자리)
            public bool IsDrawn;                // 섀도맵이 그려져 있는가
            public bool HasMovers;              // 움직이는 것을 덧그려 둔 상태인가
            public Vertex3f Position;           // 그린 때의 자리
            public Vertex4f Axis;               // 그린 때의 원뿔 축
            public float OuterCos;              // 그린 때의 바깥 각
            public float Radius;                // 그린 때의 반지름
            public int Version;                 // 그린 때의 캐스터 버전
            public long DrawnFrame;             // 그린 프레임
            public float Strength;              // 그림자의 진하기 (0 ~ 1)
            public float Score;                 // 카메라에서의 거리
        }

        private readonly Slot[] _slots = new Slot[SLOTS];                       // 그림자 자리
        private readonly List<Ranked> _ranked = new List<Ranked>();             // 이번 프레임의 광원 순서
        private readonly List<Slot> _byScore = new List<Slot>();                // 가까운 것부터 늘어놓은 자리
        private readonly List<Vertex4f> _movers = new List<Vertex4f>();         // 한 광원에 닿는 움직이는 것
        private readonly float[] _clearDepth = { 1f };                          // 깊이를 지우는 값
        private readonly uint _framebuffer;                                     // 깊이만 있는 프레임버퍼
        private readonly uint _readFramebuffer;                                 // 그려 둔 것을 옮길 때 읽는 프레임버퍼
        private readonly uint _pointCache;                                      // 점광원: 움직이지 않는 것만
        private readonly uint _pointMap;                                        // 점광원: 셰이더가 읽는 것
        private readonly uint _spotCache;                                       // 스폿광: 움직이지 않는 것만
        private readonly uint _spotMap;                                         // 스폿광: 셰이더가 읽는 것
        private long _frame;                                                    // 프레임 번호
        private int _redrawCount;                                               // 마지막으로 읽은 뒤에 다시 그린 광원의 수

        /// <summary>셰이더가 읽는 점광원 섀도맵 (깊이 배열, 자리마다 6장)</summary>
        public uint PointMap => _pointMap;

        /// <summary>셰이더가 읽는 스폿광 섀도맵 (깊이 배열, 자리마다 1장)</summary>
        public uint SpotMap => _spotMap;

        /// <summary>지금 그림자가 있는 광원의 수</summary>
        public int ActiveCount
        {
            get
            {
                int count = 0;
                foreach (Slot slot in _slots)
                    if (slot.Light != null && slot.IsDrawn && slot.Strength > 0f) count++;
                return count;
            }
        }

        /// <summary>
        /// 생성자 (GL 컨텍스트 필요)
        /// </summary>
        public LocalShadowMaps()
        {
            for (int i = 0; i < SLOTS; i++) _slots[i] = new Slot();

            _pointCache = CreateMap(POINT_SIZE, SLOTS * FACES_PER_POINT);
            _pointMap = CreateMap(POINT_SIZE, SLOTS * FACES_PER_POINT);
            _spotCache = CreateMap(SPOT_SIZE, SLOTS);
            _spotMap = CreateMap(SPOT_SIZE, SLOTS);

            _framebuffer = CreateDepthFramebuffer();
            _readFramebuffer = CreateDepthFramebuffer();
        }

        /// <summary>
        /// 자리를 나누고 필요한 섀도맵을 그린다. 프레임버퍼와 뷰포트는 부른 쪽에서 다시 붙인다
        /// </summary>
        /// <param name="camera">화면의 카메라</param>
        /// <param name="lights">월드의 광원</param>
        /// <param name="caster">그림자를 드리우는 것</param>
        public void Update(Camera camera, List<PointLight> lights, ILocalShadowCaster caster)
        {
            _frame++;
            Assign(camera, lights);

            Slot redraw = FindRedraw(caster.Version);

            Gl.BindFramebuffer(FramebufferTarget.Framebuffer, _framebuffer);
            Gl.Disable(EnableCap.CullFace);
            Gl.Disable(EnableCap.Blend);
            Gl.Enable(EnableCap.DepthTest);
            Gl.DepthFunc(DepthFunction.Less);
            Gl.DepthMask(true);

            if (redraw != null) DrawStatic(camera, redraw, caster);
            DrawMovers(camera, redraw, caster);

            Gl.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
        }

        /// <summary>광원의 그림자를 셰이더에 알릴 값. 그림자가 없으면 false</summary>
        /// <param name="light">광원</param>
        /// <param name="position">섀도맵을 그린 자리 (월드)</param>
        /// <param name="slot">자리 번호</param>
        /// <param name="strength">진하기 (0 ~ 1)</param>
        public bool TryGet(PointLight light, out Vertex3f position, out int slot, out float strength)
        {
            for (int i = 0; i < SLOTS; i++)
            {
                Slot s = _slots[i];
                if (s.Light != light || !s.IsDrawn || s.Strength <= 0f) continue;

                position = s.Position;
                slot = i;
                strength = s.Strength;
                return true;
            }

            position = Vertex3f.Zero;
            slot = -1;
            strength = 0f;
            return false;
        }

        /// <summary>마지막으로 부른 뒤에 다시 그린 광원의 수를 돌려주고 0 으로 한다.</summary>
        public int TakeRedrawCount()
        {
            int count = _redrawCount;
            _redrawCount = 0;
            return count;
        }

        /// <summary>GL 자원을 지운다</summary>
        public void Dispose()
        {
            Gl.DeleteFramebuffers(_framebuffer, _readFramebuffer);
            Gl.DeleteTextures(_pointCache, _pointMap, _spotCache, _spotMap);
        }

        /// <summary>가까운 광원에 자리를 주고 그림자의 진하기를 정한다.</summary>
        private void Assign(Camera camera, List<PointLight> lights)
        {
            Vertex3f eye = camera.Position;
            Vertex3f right = camera.Right, up = camera.Up, forward = camera.Forward;

            _ranked.Clear();
            for (int i = 0; i < lights.Count; i++)
            {
                PointLight light = lights[i];
                if (!light.IsEnabled || light.Intensity <= 0f) continue;

                Vertex3f relative = light.Position - eye;
                float score = (float)Math.Sqrt(relative.Dot(relative));
                Vertex3f center = new Vertex3f(relative.Dot(right), relative.Dot(up), relative.Dot(forward));
                if (!LightExtent.IsSphereInView(center, light.Radius, camera.FocalLength, camera.AspectRatio, camera.CloseNear))
                    score *= OUT_OF_VIEW_PENALTY;

                if (score < MAX_DISTANCE) _ranked.Add(new Ranked { Light = light, Score = score });
            }
            _ranked.Sort(BY_SCORE);

            int count = Math.Min(_ranked.Count, SLOTS);
            float cutoff = _ranked.Count > SLOTS ? _ranked[SLOTS].Score : MAX_DISTANCE;

            // 뽑히지 못한 광원의 자리를 비운다
            foreach (Slot slot in _slots)
            {
                if (slot.Light == null) continue;

                bool isKept = false;
                for (int i = 0; i < count && !isKept; i++) isKept = _ranked[i].Light == slot.Light;
                if (!isKept) Release(slot);
            }

            for (int i = 0; i < count; i++)
            {
                Slot slot = FindSlot(_ranked[i].Light) ?? FindSlot(null);
                slot.Light = _ranked[i].Light;
                slot.Score = _ranked[i].Score;
                slot.Strength = Math.Max(0f, Math.Min(1f, (cutoff - slot.Score) / (cutoff * FADE_BAND)));
            }
        }

        private Slot FindSlot(PointLight light)
        {
            foreach (Slot slot in _slots)
                if (slot.Light == light) return slot;
            return null;
        }

        /// <summary>이번 프레임에 다시 그릴 자리 하나. 없으면 null. 처음인 것이 먼저이고, 다음은 오래된 것이다</summary>
        private Slot FindRedraw(int version)
        {
            Slot found = null;
            foreach (Slot slot in _slots)
            {
                if (slot.Light == null || !IsDirty(slot, version)) continue;

                if (found == null) found = slot;
                else if (slot.IsDrawn != found.IsDrawn) found = slot.IsDrawn ? found : slot;
                else if (slot.IsDrawn ? slot.DrawnFrame < found.DrawnFrame : slot.Score < found.Score) found = slot;
            }
            return found;
        }

        /// <summary>광원의 모든 면에 움직이지 않는 것을 그리고, 셰이더가 읽는 쪽으로 옮긴다.</summary>
        private void DrawStatic(Camera camera, Slot slot, ILocalShadowCaster caster)
        {
            PointLight light = slot.Light;
            slot.Position = light.Position;
            slot.Axis = light.ConeAxis;
            slot.OuterCos = light.ConeOuterCos;
            slot.Radius = light.Radius;
            slot.Version = caster.Version;
            slot.DrawnFrame = _frame;
            slot.IsDrawn = true;
            _redrawCount++;

            bool isSpot = IsSpot(slot);
            int index = Array.IndexOf(_slots, slot);
            int faces = isSpot ? 1 : FACES_PER_POINT;
            for (int face = 0; face < faces; face++)
            {
                Matrix4x4f matrix = GetFaceMatrix(slot, face, out _, out _, out _);
                Bind(isSpot ? _spotCache : _pointCache, isSpot, index, face);
                Gl.ClearBuffer(OpenGL.Buffer.Depth, 0, _clearDepth);
                caster.DrawStatic(camera, matrix, slot.Position, slot.Radius);
            }
            Restore(slot, index);
        }

        /// <summary>가장 가까운 광원들에 움직이는 것을 덧그린다. 더는 덧그리지 않는 자리는 되돌린다.</summary>
        /// <param name="restored">이번 프레임에 방금 옮겨 놓은 자리 (없으면 null)</param>
        private void DrawMovers(Camera camera, Slot restored, ILocalShadowCaster caster)
        {
            _byScore.Clear();
            foreach (Slot slot in _slots)
                if (slot.Light != null && slot.IsDrawn) _byScore.Add(slot);
            _byScore.Sort((a, b) => a.Score.CompareTo(b.Score));

            for (int i = 0; i < _byScore.Count; i++)
            {
                Slot slot = _byScore[i];
                _movers.Clear();
                if (i < MOVER_LIGHTS) caster.CollectMovers(slot.Position, slot.Radius, _movers);

                int index = Array.IndexOf(_slots, slot);
                if (slot.HasMovers && slot != restored) Restore(slot, index);
                slot.HasMovers = _movers.Count > 0;
                if (!slot.HasMovers) continue;

                bool isSpot = IsSpot(slot);
                int faces = isSpot ? 1 : FACES_PER_POINT;
                for (int face = 0; face < faces; face++)
                {
                    Matrix4x4f matrix = GetFaceMatrix(slot, face, out Vertex3f forward, out Vertex3f right, out Vertex3f up);
                    if (!isSpot && !IsInFace(slot.Position, forward, right, up)) continue;

                    Bind(isSpot ? _spotMap : _pointMap, isSpot, index, face);
                    caster.DrawMovers(camera, matrix, slot.Position, slot.Radius);
                }
            }
        }

        /// <summary>움직이는 것 가운데 하나라도 90도 면 안에 걸치는가.</summary>
        private bool IsInFace(Vertex3f position, Vertex3f forward, Vertex3f right, Vertex3f up)
        {
            const float SQRT2 = 1.4142136f;
            foreach (Vertex4f sphere in _movers)
            {
                Vertex3f v = new Vertex3f(sphere.x - position.x, sphere.y - position.y, sphere.z - position.z);
                float depth = v.Dot(forward);
                float reach = sphere.w * SQRT2;
                if (depth > -sphere.w && Math.Abs(v.Dot(right)) - depth <= reach && Math.Abs(v.Dot(up)) - depth <= reach) return true;
            }
            return false;
        }

        /// <summary>움직이지 않는 것만 그린 것을 셰이더가 읽는 쪽으로 옮긴다. 끝나면 `_framebuffer` 가 붙어 있다.</summary>
        private void Restore(Slot slot, int index)
        {
            bool isSpot = IsSpot(slot);
            uint source = isSpot ? _spotCache : _pointCache;
            uint target = isSpot ? _spotMap : _pointMap;
            int size = isSpot ? SPOT_SIZE : POINT_SIZE;
            int first = isSpot ? index : index * FACES_PER_POINT;
            int layers = isSpot ? 1 : FACES_PER_POINT;

            Gl.BindFramebuffer(FramebufferTarget.ReadFramebuffer, _readFramebuffer);
            Gl.BindFramebuffer(FramebufferTarget.DrawFramebuffer, _framebuffer);
            for (int layer = first; layer < first + layers; layer++)
            {
                Gl.FramebufferTextureLayer(FramebufferTarget.ReadFramebuffer, FramebufferAttachment.DepthAttachment, source, 0, layer);
                Gl.FramebufferTextureLayer(FramebufferTarget.DrawFramebuffer, FramebufferAttachment.DepthAttachment, target, 0, layer);
                Gl.BlitFramebuffer(0, 0, size, size, 0, 0, size, size, ClearBufferMask.DepthBufferBit, BlitFramebufferFilter.Nearest);
            }
            Gl.BindFramebuffer(FramebufferTarget.Framebuffer, _framebuffer);
        }

        private void Bind(uint map, bool isSpot, int index, int face)
        {
            int layer = isSpot ? index : index * FACES_PER_POINT + face;
            int size = isSpot ? SPOT_SIZE : POINT_SIZE;
            Gl.FramebufferTextureLayer(FramebufferTarget.Framebuffer, FramebufferAttachment.DepthAttachment, map, 0, layer);
            Gl.Viewport(0, 0, size, size);
        }

        /// <summary>색 버퍼가 없는 프레임버퍼를 만든다.</summary>
        private static uint CreateDepthFramebuffer()
        {
            uint framebuffer = Gl.GenFramebuffer();
            Gl.BindFramebuffer(FramebufferTarget.Framebuffer, framebuffer);
            Gl.DrawBuffer(DrawBufferMode.None);
            Gl.ReadBuffer((ReadBufferMode)Gl.NONE);   // 이 버전의 열거형에는 None 이 없어 상수를 캐스트한다
            Gl.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
            return framebuffer;
        }

        private static void Release(Slot slot)
        {
            slot.Light = null;
            slot.IsDrawn = false;
            slot.HasMovers = false;
            slot.Strength = 0f;
        }

        private static bool IsSpot(Slot slot) => slot.OuterCos > -1.5f;

        private static bool IsDirty(Slot slot, int version)
        {
            if (!slot.IsDrawn || slot.Version != version) return true;

            PointLight light = slot.Light;
            Vertex3f moved = light.Position - slot.Position;
            if (moved.Dot(moved) > MOVE_THRESHOLD * MOVE_THRESHOLD) return true;
            if (light.Radius != slot.Radius || light.ConeOuterCos != slot.OuterCos) return true;

            Vertex4f axis = light.ConeAxis;
            return axis.x != slot.Axis.x || axis.y != slot.Axis.y || axis.z != slot.Axis.z;
        }

        /// <summary>면 하나의 투영 x 뷰 행렬 (월드 좌표 기준)과 그 면의 방향.</summary>
        private static Matrix4x4f GetFaceMatrix(Slot slot, int face, out Vertex3f forward, out Vertex3f right, out Vertex3f up)
        {
            float scale;
            float size;
            if (IsSpot(slot))
            {
                forward = new Vertex3f(slot.Axis.x, slot.Axis.y, slot.Axis.z);
                Vertex3f reference = Math.Abs(forward.z) > 0.99f ? new Vertex3f(1f, 0f, 0f) : new Vertex3f(0f, 0f, 1f);
                right = Cross(reference, forward).Normalized;
                up = Cross(forward, right);
                float cos = Math.Max(slot.OuterCos, 1e-3f);
                float tan = Math.Min((float)Math.Sqrt(Math.Max(0f, 1f - cos * cos)) / cos, MAX_SPOT_TAN);
                size = SPOT_SIZE;
                scale = (size - BORDER) / size / tan;
            }
            else
            {
                forward = FACES[face][0];
                right = FACES[face][1];
                up = FACES[face][2];
                size = POINT_SIZE;
                scale = (size - BORDER) / size;
            }

            float far = Math.Max(slot.Radius, NEAR * 2f);
            float a = (far + NEAR) / (far - NEAR);
            float b = -2f * far * NEAR / (far - NEAR);
            Vertex3f p = slot.Position;

            // Matrix4x4f 의 첨자는 [열, 행] 이다
            Matrix4x4f m = new Matrix4x4f();
            SetRow(ref m, 0, right * scale, -right.Dot(p) * scale);
            SetRow(ref m, 1, up * scale, -up.Dot(p) * scale);
            SetRow(ref m, 2, forward * a, -forward.Dot(p) * a + b);
            SetRow(ref m, 3, forward, -forward.Dot(p));
            return m;
        }

        private static void SetRow(ref Matrix4x4f m, uint row, Vertex3f xyz, float w)
        {
            m[0, row] = xyz.x;
            m[1, row] = xyz.y;
            m[2, row] = xyz.z;
            m[3, row] = w;
        }

        private static Vertex3f Cross(Vertex3f a, Vertex3f b)
            => new Vertex3f(a.y * b.z - a.z * b.y, a.z * b.x - a.x * b.z, a.x * b.y - a.y * b.x);

        /// <summary>비교 샘플링을 하는 16비트 깊이 배열을 만든다.</summary>
        private static uint CreateMap(int size, int layers)
        {
            uint texture = Gl.GenTexture();
            Gl.ActiveTexture(TextureUnit.Texture0);
            Gl.BindTexture(TextureTarget.Texture2dArray, texture);
            Gl.TexImage3D(TextureTarget.Texture2dArray, 0, InternalFormat.DepthComponent16, size, size, layers, 0,
                PixelFormat.DepthComponent, PixelType.Float, IntPtr.Zero);
            Gl.TexParameter(TextureTarget.Texture2dArray, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Linear);
            Gl.TexParameter(TextureTarget.Texture2dArray, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
            Gl.TexParameter(TextureTarget.Texture2dArray, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
            Gl.TexParameter(TextureTarget.Texture2dArray, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
            Gl.TexParameter(TextureTarget.Texture2dArray, TextureParameterName.TextureCompareMode, COMPARE_REF_TO_TEXTURE);
            Gl.TexParameter(TextureTarget.Texture2dArray, TextureParameterName.TextureCompareFunc, (int)DepthFunction.Lequal);
            Gl.BindTexture(TextureTarget.Texture2dArray, 0);
            return texture;
        }
    }
}
