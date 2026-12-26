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
    /// 심은 포기 가운데 보이는 것을 GPU 에서 골라 그린다. 층(`PlantLayer`)은 큰 풀(억새, 갈대), 들꽃, 낮은 잡초 셋이다
    ///
    /// ## 한 프레임 (층마다)
    /// 1. 새로 들어온 셀과 땅이 바뀐 셀에 심는다 (`PlantField`). 대개 심을 것이 없다
    /// 2. 컴퓨트가 셀을 거리, 화면, HiZ 로 거르고, 남은 셀의 포기를 LOD 와 모양마다 나누어 담는다 (`PlantBatch.Cull`)
    /// 3. `MultiDrawElementsIndirect` 한 번으로 그린다 (`PlantBatch.Draw`)
    /// 4. 바람(`Wind`)과 밟힌 자리(`PlantTrample`)는 정점 셰이더가 그릴 때마다 눕힌다. 심은 것은 바뀌지 않는다
    ///
    /// > 시간은 층마다 따로 잰다: `Plant_Silver`, `Plant_Meadow`, `Plant_Weed`
    /// ! G-버퍼가 묶여 있고 카메라 UBO 가 근거리 클립으로 올라가 있을 때 부른다
    /// </summary>
    public sealed class PlantRenderer : IDisposable
    {
        private const uint BINDING_PRESSES = 14;        // 그릴 때의 눌린 자리 (SSBO). 고를 때의 간접 명령과 번갈아 쓴다

        private static readonly PlantLayer[] LAYERS = { PlantLayer.SILVER, PlantLayer.MEADOW, PlantLayer.WEED };       // 그리는 차례. 키가 큰 것을 먼저 그려 뒤의 픽셀을 아낀다

        private readonly PlantField[] _fields = new PlantField[LAYERS.Length];      // 층마다 심은 포기
        private readonly PlantBatch[] _batches = new PlantBatch[LAYERS.Length];     // 층마다의 메시와 명령
        private readonly PlantPlaceShader _placeShader; // 심는 셰이더
        private readonly PlantCullShader _cullShader;   // 고르는 셰이더
        private readonly PlantDrawShader _drawShader;   // 그리는 셰이더
        private readonly PlantTrample _trample = new PlantTrample();     // 밟힌 자리
        private readonly HierarchyZBuffer _hiZ;         // 가려진 것을 거를 HiZ

        /// <summary>그리는가</summary>
        public bool IsEnabled { get; set; } = true;

        /// <summary>가려진 셀을 HiZ 로 거르는가</summary>
        public bool IsHiZCulled { get; set; } = true;

        /// <summary>바람. null 이면 움직이지 않는다</summary>
        public Wind Wind { get; set; }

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
            _cullShader = new PlantCullShader(StrRes.PROJECT_PATH);
            _drawShader = new PlantDrawShader(StrRes.PROJECT_PATH);
            for (int i = 0; i < LAYERS.Length; i++)
            {
                _fields[i] = new PlantField(streamer, _placeShader, LAYERS[i]);
                _batches[i] = new PlantBatch(LAYERS[i]);
            }
        }

        /// <summary>그리기를 켜고 끈다. 켜졌으면 true.</summary>
        public bool ToggleEnabled() => IsEnabled = !IsEnabled;

        /// <summary>심고, 고르고, 그린다. 프레임에 한 번 부른다.</summary>
        /// <param name="camera">카메라. 피봇이 캐릭터이다</param>
        public void Render(Camera camera)
        {
            if (!IsEnabled) return;

            Vertex3f center = camera.PivotPosition;
            Gl.Disable(EnableCap.CullFace);     // 잎은 양면이다
            Gl.Disable(EnableCap.Blend);
            for (int i = 0; i < LAYERS.Length; i++)
            {
                GpuTimerManager.Begin(LAYERS[i].TimerName);
                RenderLayer(i, center);
                GpuTimerManager.End(LAYERS[i].TimerName);
            }
            Gl.Enable(EnableCap.CullFace);
        }

        public void Dispose()
        {
            foreach (PlantField field in _fields) field.Dispose();
            foreach (PlantBatch batch in _batches) batch.Dispose();
            _trample.Dispose();
            _placeShader.Dispose();
            _cullShader.Dispose();
            _drawShader.Dispose();
        }

        private void RenderLayer(int index, Vertex3f center)
        {
            PlantLayer layer = LAYERS[index];
            _fields[index].Update(center);
            _fields[index].Bind();
            _batches[index].Cull(_cullShader, center, IsHiZCulled ? _hiZ : null);

            int pressCount = _trample.Upload(BINDING_PRESSES);
            _drawShader.Bind();
            _drawShader.LoadLayer(layer, center);
            if (Wind != null) _drawShader.LoadMotion(Wind.Flow, Wind.PlantStrength * layer.WindScale, pressCount);
            else _drawShader.LoadMotion(new Vertex4f(1.0f, 0.0f, 0.0f, 0.0f), 0.0f, pressCount);
            _batches[index].Draw();
            _drawShader.Unbind();
        }
    }
}