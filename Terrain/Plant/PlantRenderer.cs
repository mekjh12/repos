using Camera3d;
using Common;
using Common.Abstractions;
using Occlusion;
using OpenGL;
using System;
using Terrain.Streamer;
using ZetaExt;

namespace Terrain.Plant
{
    /// <summary>
    /// # 포기 그리기 (PlantRenderer)
    /// 심은 포기 가운데 보이는 것을 GPU 에서 골라 그린다. 층(`PlantLayer`)은 큰 풀(억새, 갈대), 작물(벼, 볏단, 밭작물), 들꽃, 낮은 잡초 넷이다
    ///
    /// ## 한 프레임 (층마다)
    /// 1. 새로 들어온 셀과 땅이 바뀐 셀에 심는다 (`PlantField`). 대개 심을 것이 없다
    /// 2. 컴퓨트가 셀을 거리, 화면, HiZ 로 거르고, 남은 셀의 포기를 LOD 와 모양마다 나누어 담는다 (`PlantBatch.Cull`)
    /// 3. `MultiDrawElementsIndirect` 한 번으로 그린다 (`PlantBatch.Draw`)
    /// 4. 바람(`Wind`)과 밟힌 자리(`PlantTrample`)는 정점 셰이더가 그릴 때마다 눕힌다. 심은 것은 바뀌지 않는다
    ///
    /// ## 작물
    /// 벼와 볏단, 밭작물을 다 심어 두고, 절기(`Clock`)에 맞는 것만 골라 그린다 -> 절기를 바꿔도 다시 심지 않는다
    ///
    /// ## 그림자
    /// 큰 풀만 섀도맵에 그린다 (`RenderShadow`). 섀도맵은 화면보다 먼저 그리므로 지난 프레임에 고른 포기를 쓴다
    ///
    /// > 시간은 층마다 따로 잰다: `Plant_Silver`, `Plant_Crop`, `Plant_Meadow`, `Plant_Weed`
    /// ! G-버퍼가 묶여 있고 카메라 UBO 가 근거리 클립으로 올라가 있을 때 부른다
    /// </summary>
    public sealed class PlantRenderer : IDisposable
    {
        private const uint BINDING_PRESSES = 14;        // 그릴 때의 눌린 자리 (SSBO). 고를 때의 간접 명령과 번갈아 쓴다

        private static readonly PlantLayer[] LAYERS = { PlantLayer.SILVER, PlantLayer.CROP, PlantLayer.MEADOW, PlantLayer.WEED };       // 그리는 차례. 키가 큰 것을 먼저 그려 뒤의 픽셀을 아낀다

        private readonly PlantField[] _fields = new PlantField[LAYERS.Length];      // 층마다 심은 포기
        private readonly PlantBatch[] _batches = new PlantBatch[LAYERS.Length];     // 층마다의 메시와 명령
        private readonly PlantPlaceShader _placeShader; // 풀을 심는 셰이더
        private readonly PlantPlaceShader _cropShader;  // 작물을 심는 셰이더
        private readonly PlantCullShader _cullShader;   // 고르는 셰이더
        private readonly PlantDrawShader _drawShader;   // 그리는 셰이더
        private readonly PlantShadowShader _shadowShader;   // 섀도맵에 그리는 셰이더
        private readonly PlantTrample _trample = new PlantTrample();     // 밟힌 자리
        private readonly HierarchyZBuffer _hiZ;         // 가려진 것을 거를 HiZ
        private Vertex3f _center;                       // 마지막에 고를 때의 캐릭터 (월드)
        private float _density = 1.0f;                  // 그리는 비율 (0 ~ 1)

        /// <summary>그리는가</summary>
        public bool IsEnabled { get; set; } = true;

        /// <summary>큰 풀이 그림자를 드리우는가</summary>
        public bool IsShadowed { get; set; } = true;

        /// <summary>심은 포기 가운데 그리는 비율 (0 ~ 1). 다시 심지 않고 바로 바뀐다. 작물은 줄이지 않는다</summary>
        public float Density
        {
            get => _density;
            set => _density = Math.Max(0.0f, Math.Min(1.0f, value));
        }

        /// <summary>가려진 셀을 HiZ 로 거르는가</summary>
        public bool IsHiZCulled { get; set; } = true;

        /// <summary>바람. null 이면 움직이지 않는다</summary>
        public Wind Wind { get; set; }

        /// <summary>때. 작물이 이 절기의 모습으로 자란다. null 이면 처음의 절기(`WorldClock.DEFAULT_TERM`)이다</summary>
        public WorldClock Clock { get; set; }

        /// <summary>캐릭터가 밟은 자리. 프레임마다 `Update` 와 `Press` 를 부른다</summary>
        public PlantTrample Trample => _trample;

        /// <summary>집과 담이 덮은 자리를 알려 주는 것. null 이면 비우지 않는다</summary>
        public IGroundCover GroundCover
        {
            get => _fields[0].GroundCover;
            set
            {
                foreach (PlantField field in _fields) field.GroundCover = value;
            }
        }

        /// <summary>
        /// 생성자 (GL 컨텍스트 필요)
        /// </summary>
        /// <param name="streamer">지형 스트리머</param>
        /// <param name="hiZ">HiZ. null 이면 거르지 않는다</param>
        public PlantRenderer(TerrainStreamingManager2 streamer, HierarchyZBuffer hiZ)
        {
            _hiZ = hiZ;
            _placeShader = new PlantPlaceShader(StrRes.PROJECT_PATH);
            _cropShader = new PlantPlaceShader(StrRes.PROJECT_PATH, isCrop: true);
            _cullShader = new PlantCullShader(StrRes.PROJECT_PATH);
            _drawShader = new PlantDrawShader(StrRes.PROJECT_PATH);
            _shadowShader = new PlantShadowShader(StrRes.PROJECT_PATH);
            for (int i = 0; i < LAYERS.Length; i++)
            {
                _fields[i] = new PlantField(streamer, LAYERS[i].IsCrop ? _cropShader : _placeShader, LAYERS[i]);
                _batches[i] = new PlantBatch(LAYERS[i]);
            }
        }

        /// <summary>그리기를 켜고 끈다. 켜졌으면 true.</summary>
        public bool ToggleEnabled() => IsEnabled = !IsEnabled;

        /// <summary>큰 풀의 그림자를 켜고 끈다. 켜졌으면 true.</summary>
        public bool ToggleShadowed() => IsShadowed = !IsShadowed;

        /// <summary>심고, 고르고, 그린다. 프레임에 한 번 부른다.</summary>
        /// <param name="camera">카메라. 피봇이 캐릭터이다</param>
        public void Render(Camera camera)
        {
            if (!IsEnabled) return;

            _center = camera.PivotPosition;
            Gl.Disable(EnableCap.CullFace);     // 잎은 양면이다
            Gl.Disable(EnableCap.Blend);
            for (int i = 0; i < LAYERS.Length; i++)
            {
                GpuTimerManager.Begin(LAYERS[i].TimerName);
                RenderLayer(i);
                GpuTimerManager.End(LAYERS[i].TimerName);
            }
            Gl.Enable(EnableCap.CullFace);
        }

        /// <summary>
        /// 큰 풀을 섀도맵에 그린다. 지난 프레임에 화면에 그린 포기를 그대로 쓴다
        /// ! 섀도맵이 묶여 있고 카메라 UBO 가 화면의 카메라일 때 부른다. 35 m 밖의 그림자는 없으므로 가장 가까운 캐스케이드에만 부른다
        /// </summary>
        /// <param name="lightViewProj">광원의 투영 x 뷰 행렬</param>
        public void RenderShadow(Matrix4x4f lightViewProj)
        {
            if (!IsEnabled || !IsShadowed) return;

            for (int i = 0; i < LAYERS.Length; i++)
            {
                if (!LAYERS[i].IsShadowed) continue;

                _fields[i].Bind();
                _shadowShader.Bind();
                _shadowShader.LoadLight(lightViewProj);
                LoadPose(_shadowShader, LAYERS[i]);
                _batches[i].DrawShadow();
                _shadowShader.Unbind();
            }
        }

        public void Dispose()
        {
            foreach (PlantField field in _fields) field.Dispose();
            foreach (PlantBatch batch in _batches) batch.Dispose();
            _trample.Dispose();
            _placeShader.Dispose();
            _cropShader.Dispose();
            _cullShader.Dispose();
            _drawShader.Dispose();
            _shadowShader.Dispose();
        }

        private void RenderLayer(int index)
        {
            _fields[index].Update(_center);
            _fields[index].Bind();
            _batches[index].Cull(_cullShader, _center, GetDensity(LAYERS[index]), GetTerm(), IsHiZCulled ? _hiZ : null);

            _drawShader.Bind();
            LoadPose(_drawShader, LAYERS[index]);
            _batches[index].Draw();
            _drawShader.Unbind();
        }

        /// <summary>층의 값, 바람, 밟힌 자리를 올린다. 셰이더가 묶여 있어야 한다.</summary>
        private void LoadPose(PlantPoseShader shader, PlantLayer layer)
        {
            int pressCount = _trample.Upload(BINDING_PRESSES);
            shader.LoadLayer(layer, _center, GetDensity(layer), GetTerm());
            if (Wind != null) shader.LoadMotion(Wind.Flow, Wind.PlantStrength * layer.WindScale, pressCount);
            else shader.LoadMotion(new Vertex4f(1.0f, 0.0f, 0.0f, 0.0f), 0.0f, pressCount);
        }

        private float GetTerm() => Clock?.TermTime ?? WorldClock.DEFAULT_TERM;

        private float GetDensity(PlantLayer layer) => layer.IsCrop ? 1.0f : _density;
    }
}