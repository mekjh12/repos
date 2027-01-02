using Common;
using Common.Abstractions;
using Characters;
using Light;
using OpenGL;
using System;
using System.Collections.Generic;
using ZetaExt;

namespace csgl3d
{
    // ── 점광원과 스폿광 ──────────────────────────────────────────
    // 그림자는 가까운 광원 8개에만 있다. 집과 절벽은 그려 두고 쓰고, 캐릭터는 가장 가까운 2개에 덧그린다
    // 빛은 LocalLightRenderer 가 그림 한 장에 모으고 디퍼드가 알베도에 곱한다. 낮에는 노출이 낮아 거의 보이지 않는다
    // - 초롱 들기: 캐릭터가 든 초롱 하나
    // - 시험 광원: 둘레에 점광원 60개와 스폿광 4개. 빛의 모양과 속도(F7 의 Blit_Light)를 확인한다
    public partial class FormTerrain2
    {
        private const float LANTERN_INTENSITY = 3f;         // 초롱의 밝기
        private const float LANTERN_RADIUS = 11f;           // 초롱의 빛이 닿는 거리 (m)
        private const float LANTERN_HEIGHT = 1.0f;          // 발에서 초롱까지의 높이 (m)
        private const float LANTERN_AHEAD = 0.3f;           // 몸의 앞쪽으로 (m)
        private const float LANTERN_SIDE = 0.35f;           // 몸의 오른쪽으로 (m)
        private const float LANTERN_FLICKER = 0.05f;        // 불꽃이 흔들려 밝기가 바뀌는 비율
        private const int TEST_COLUMNS = 8;                 // 시험 광원을 놓는 격자의 한 변
        private const float TEST_SPACING = 7f;              // 격자의 간격 (m)
        private const float TEST_JITTER = 2f;               // 격자에서 벗어나는 거리 (m)
        private const float TEST_HEIGHT = 2.2f;             // 시험 점광원의 높이 (m)
        private const float TEST_SPOT_HEIGHT = 5f;          // 시험 스폿광의 높이 (m)
        private const float SHADOW_PIECE_MARGIN = 8f;       // 부재의 가운데가 빛 밖이어도 걸칠 수 있는 거리 (m)
        private const float SHADOW_MOVER_RADIUS = 1.6f;     // 캐릭터를 감싸는 공의 반지름 (m)
        private const float SHADOW_MOVER_HEIGHT = 1.0f;     // 발에서 그 공의 가운데까지 (m)
        private const int TEST_SEED = 7;                    // 시험 광원의 자리를 정하는 씨앗
        private static readonly Vertex3f LANTERN_COLOR = new Vertex3f(1.0f, 0.55f, 0.22f);     // 초롱의 색
        private static readonly Vertex3f[] TEST_COLORS =    // 시험 점광원의 색
        {
            new Vertex3f(1.0f, 0.55f, 0.22f), new Vertex3f(1.0f, 0.7f, 0.35f), new Vertex3f(1.0f, 0.35f, 0.15f),
            new Vertex3f(0.35f, 0.55f, 1.0f), new Vertex3f(0.45f, 1.0f, 0.5f),
        };

        private LocalLightRenderer _localLights;                            // 점광원과 스폿광
        private PointLight _lantern;                                        // 캐릭터가 든 초롱
        private readonly List<PointLight> _testLights = new List<PointLight>();      // 시험 광원 (비어 있으면 끔)
        private bool _isLanternOn;                                          // 초롱을 들었는가
        private ILocalShadowCaster _localShadowCaster;                      // 광원의 그림자를 드리우는 것

        /// <summary>광원 그리기와 초롱을 만든다.</summary>
        private void InitLocalLights()
        {
            _localLights = new LocalLightRenderer(StrRes.PROJECT_PATH);
            _lantern = new PointLight(Vertex3f.Zero, LANTERN_COLOR, LANTERN_INTENSITY, LANTERN_RADIUS) { IsEnabled = false };
            _localLights.Add(_lantern);
            _localShadowCaster = new LocalShadowCaster(this);
        }

        /// <summary>초롱을 캐릭터를 따라 옮기고 불꽃을 흔든다. 캐릭터를 옮긴 뒤에 매 프레임 부른다.</summary>
        private void UpdateLantern(Camera camera)
        {
            if (_lantern == null) return;

            var player = _characters?.Player;
            _lantern.IsEnabled = _isLanternOn && player != null;
            if (!_lantern.IsEnabled) return;

            Vertex3f foot = player.FootWorld;
            Vertex3f forward = player.Forward;
            Vertex3f right = new Vertex3f(forward.y, -forward.x, 0f);
            _lantern.Position = foot + forward * LANTERN_AHEAD + right * LANTERN_SIDE + new Vertex3f(0f, 0f, LANTERN_HEIGHT);

            float time = camera.Time;
            float wave = (float)(Math.Sin(time * 11.0) * 0.6 + Math.Sin(time * 23.7) * 0.4);
            _lantern.Intensity = LANTERN_INTENSITY * (1f + LANTERN_FLICKER * wave);
        }

        /// <summary>광원의 빛을 구해 디퍼드 셰이더에 올린다. 디퍼드 앞에 부른다.</summary>
        private void RenderLocalLights(Camera camera, int width, int height)
        {
            using (new Probe("Shadow_Light"))
            {
                _localLights.UpdateShadows(camera, _localShadowCaster);
            }

            using (new Probe("Blit_Light"))
            {
                _localLights.Render(camera, _gbuffer.NormalTextureId, _gbuffer.DepthTextureId, _gbuffer.DepthRenderbufferId, width, height);

                _deferredShadingShader.Bind();
                _deferredShadingShader.LoadLocalLight(_localLights.Texture);
                _deferredShadingShader.Unbind();
            }
        }

        /// <summary>초롱을 들거나 내려놓는다.</summary>
        private void ToggleLantern()
        {
            _isLanternOn = !_isLanternOn;
            _hudGroup.SetText("culled", _isLanternOn ? "초롱을 들었습니다 (어두울 때 잘 보입니다)" : "초롱을 내려놓았습니다");
        }

        /// <summary>시험 광원을 둘레에 놓거나 모두 치운다.</summary>
        private void ToggleTestLights()
        {
            if (_localLights == null) return;

            if (_testLights.Count > 0)
            {
                foreach (PointLight light in _testLights) _localLights.Remove(light);
                _testLights.Clear();
                _hudGroup.SetText("culled", "시험 광원 OFF");
                return;
            }

            CreateTestLights(_characters?.Player?.FootWorld ?? _glControl3.Camera.PivotPosition);
            foreach (PointLight light in _testLights) _localLights.Add(light);
            _hudGroup.SetText("culled", $"시험 광원 {_testLights.Count}개 (F7 의 Blit_Light)");
        }

        /// <summary>가운데 둘레의 격자에 점광원을 놓는다. 네 칸에는 아래를 비추는 스폿광을 놓는다.</summary>
        private void CreateTestLights(Vertex3f center)
        {
            Random random = new Random(TEST_SEED);
            float half = (TEST_COLUMNS - 1) * 0.5f;
            for (int row = 0; row < TEST_COLUMNS; row++)
            {
                for (int column = 0; column < TEST_COLUMNS; column++)
                {
                    float x = center.x + (column - half) * TEST_SPACING + ((float)random.NextDouble() - 0.5f) * 2f * TEST_JITTER;
                    float y = center.y + (row - half) * TEST_SPACING + ((float)random.NextDouble() - 0.5f) * 2f * TEST_JITTER;
                    float ground = _terrainStreamer.SampleHeight(x, y) ?? center.z;

                    bool isSpot = (row == 2 || row == 5) && (column == 2 || column == 5);
                    if (isSpot)
                    {
                        _testLights.Add(new SpotLight(new Vertex3f(x, y, ground + TEST_SPOT_HEIGHT), new Vertex3f(0.3f, 0.2f, -1f),
                            new Vertex3f(0.9f, 0.9f, 1.0f), 14f, 12f, 16f, 28f));
                    }
                    else
                    {
                        _testLights.Add(new PointLight(new Vertex3f(x, y, ground + TEST_HEIGHT),
                            TEST_COLORS[random.Next(TEST_COLORS.Length)], 3f, 9f));
                    }
                }
            }
        }

        /// <summary>광원의 그림자를 켜고 끈다.</summary>
        private void ToggleLocalShadow()
        {
            if (_localLights == null) return;

            _localLights.IsShadowEnabled = !_localLights.IsShadowEnabled;
            _hudGroup.SetText("culled", _localLights.IsShadowEnabled ? "광원 그림자 ON" : "광원 그림자 OFF");
        }

        /// <summary>광원의 수를 콘솔에 쓴다. F7 의 측정과 함께 부른다.</summary>
        private void PrintLightStatistics()
        {
            if (_localLights == null) return;

            Console.WriteLine($"[광원] 전체 {_localLights.Count}개, 화면에 그린 것 {_localLights.VisibleCount}개, " +
                $"그림자 {_localLights.ShadowCount}개, 지난 F7 뒤에 섀도맵을 다시 그린 횟수 {_localLights.TakeShadowRedrawCount()}");
        }

        /// <summary>광원 그리기를 해제한다. 창을 닫을 때 부른다.</summary>
        private void DisposeLocalLights()
        {
            _localLights?.Dispose();
            _localLights = null;
            _testLights.Clear();
        }

        /// <summary>광원의 그림자: 집과 절벽은 움직이지 않는 것, 캐릭터는 움직이는 것</summary>
        private sealed class LocalShadowCaster : ILocalShadowCaster
        {
            private readonly FormTerrain2 _form;        // 그릴 것을 가진 창

            public int Version
                => _form._structureRenderer == null || !_form._isStructureShadowed ? -1 : unchecked(_form._structureRenderer.ContentVersion + _form._ramparts.Version * 1009);

            public LocalShadowCaster(FormTerrain2 form) => _form = form;

            public void DrawStatic(Camera camera, Matrix4x4f lightViewProj, Vertex3f position, float radius)
            {
                if (_form._structureRenderer == null || !_form._isStructureShadowed) return;

                // 땅에 맞추는 것과 LOD 는 화면과 같아야 하므로 카메라 자리를 넘기고, 거리는 광원까지 닿게 늘린다.
                // 광원 밖의 것은 면의 프러스텀이 거른다
                Vertex3f eye = camera.Position;
                float dx = position.x - eye.x, dy = position.y - eye.y;
                float distance = (float)Math.Sqrt(dx * dx + dy * dy) + radius + SHADOW_PIECE_MARGIN;

                _form._cliffs?.RenderShadow(lightViewProj, eye, distance, STRUCTURE_SHADOW_LOD_BIAS);
                _form._rampartRenderer?.RenderShadow(lightViewProj, eye, distance, STRUCTURE_SHADOW_LOD_BIAS);
                _form._structureRenderer.RenderShadow(_form._structures, lightViewProj, camera.VPMatrix, eye, distance, STRUCTURE_SHADOW_LOD_BIAS);
            }

            public void CollectMovers(Vertex3f position, float radius, List<Vertex4f> spheres)
            {
                if (_form._characters == null || !_form._isActorPlaced) return;

                for (int i = 0; i < _form._characters.VisibleCount; i++)
                {
                    Character c = _form._characters.GetVisible(i);
                    if (c.Lod != CharacterLod.Full) continue;

                    Vertex3f center = c.FootWorld + new Vertex3f(0f, 0f, SHADOW_MOVER_HEIGHT);
                    Vertex3f to = center - position;
                    float reach = radius + SHADOW_MOVER_RADIUS;
                    if (to.Dot(to) < reach * reach) spheres.Add(new Vertex4f(center.x, center.y, center.z, SHADOW_MOVER_RADIUS));
                }
            }

            public void DrawMovers(Camera camera, Matrix4x4f lightViewProj, Vertex3f position, float radius)
            {
                for (int i = 0; i < _form._characters.VisibleCount; i++)
                {
                    Character c = _form._characters.GetVisible(i);
                    if (c.Lod != CharacterLod.Full) continue;

                    Vertex3f to = c.FootWorld - position;
                    float reach = radius + SHADOW_MOVER_RADIUS + SHADOW_MOVER_HEIGHT;
                    if (to.Dot(to) < reach * reach) c.Model.Render(camera, lightViewProj, _form._animateShader);
                }

                // 캐릭터가 바꾼 상태를 되돌린다
                Gl.Disable(EnableCap.CullFace);
                Gl.PolygonMode(MaterialFace.FrontAndBack, PolygonMode.Fill);
            }
        }
    }
}
