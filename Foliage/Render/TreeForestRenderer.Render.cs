using BillBoard;
using Foliage.LSystem;
using OpenGL;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Foliage
{
    /// <summary>
    /// TreeForestRenderer 의 매 프레임 쪽: LOD 전환 거리(SetViewport), 컬링, 그림자·화면 그리기, 임포스터.
    /// 상수·멤버변수·속성은 TreeForestRenderer.cs 에 있다.
    /// </summary>
    public sealed partial class TreeForestRenderer
    {
        // =================================================================
        //  공개함수
        // =================================================================

        /// <summary>
        /// 카메라 투영이 바뀌었으면 수종별 LOD 전환 거리를 다시 계산해 GPU 수종 테이블에 올린다.
        /// 매 프레임 Render 전에 불러도 된다 (값이 같으면 아무것도 하지 않음).
        ///
        ///   화면 높이(px) = 나무높이 ÷ 거리 × focalLength × (viewportHeight ÷ 2)
        ///   ⇒ 전환 거리 = 나무높이 × focalLength × viewportHeight ÷ (2 × 기준 px)
        ///
        /// 인스턴스 스케일은 셰이더가 (거리 ÷ 스케일) 로 반영한다.
        /// </summary>
        /// <param name="focalLength">1 / tan(수직 FOV / 2)  (Camera.FocalLength)</param>
        /// <param name="viewportHeight">뷰포트 높이 px  (Camera.Height)</param>
        public void SetViewport(float focalLength, int viewportHeight)
        {
            if (!_isReady || viewportHeight <= 0 || focalLength <= 0f) return;

            bool pixelsChanged = false;
            for (int k = 0; k < _lastScreenPixels.Length; k++)
            {
                float px = k < LodScreenPixels.Length ? LodScreenPixels[k] : 0f;
                if (px != _lastScreenPixels[k]) { _lastScreenPixels[k] = px; pixelsChanged = true; }
            }
            if (!pixelsChanged && focalLength == _lastFocalLength && viewportHeight == _lastViewportHeight)
                return;

            _lastFocalLength = focalLength;
            _lastViewportHeight = viewportHeight;

            for (int s = 0; s < _species.Length; s++)
            {
                if (_speciesFixedDistance[s]) continue;

                float h = _species[s].TreeHeight;
                _species[s].Lod1 = SwitchDistance(h, focalLength, viewportHeight, _lastScreenPixels[0]);
                _species[s].Lod2 = SwitchDistance(h, focalLength, viewportHeight, _lastScreenPixels[1]);
                _species[s].Lod3 = SwitchDistance(h, focalLength, viewportHeight, _lastScreenPixels[2]);
            }

            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, _speciesBuffer);
            GlBuffers.SubData(BufferTarget.ShaderStorageBuffer, _species, _species.Length);
            ContentVersion++;   // LOD 전환 거리가 바뀌었다
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, 0);

            UpdateSwitchDistanceReadout();
            Console.WriteLine($"[TreeForest] LOD 전환 거리 (기준 {_lastScreenPixels[0]:F0}/{_lastScreenPixels[1]:F0}px, " +
                              $"화면 {viewportHeight}px): {FormatDistance(LodSwitchDistances[0])} / {FormatDistance(LodSwitchDistances[1])}");
        }

        /// <summary>
        /// ① 명령·통계 초기화 + ② 컬링 컴퓨트.
        /// Render 가 알아서 부르지만, 그리기 전에 따로 불러도 된다 (같은 프레임이면 Render 에서 다시 하지 않는다).
        /// </summary>
        public void Cull(Matrix4x4f vp, Vertex3f camPos) => CullCore(vp, camPos, false);

        /// <summary>
        /// 섀도맵 캐스케이드 한 장에 나무 깊이를 그린다 (줄기 + 잎 알파 테스트, 먼 나무는 임포스터).
        /// 임포스터는 해를 향해 세운다. 화면의 판과 겹쳐 제 그림자에 얼룩지므로 가까운 캐스케이드에서는 빛이 나아가는 쪽으로 조금 민다.
        /// 먼 캐스케이드는 텍셀이 굵어 밀면 땅의 그림자가 사라진다 -> 밀지 않고, 디퍼드 셰이더가 제 그림자를 건너뛴다 (FOLIAGE_SHADOW_SKIP).
        /// 컬링은 광원 VP 로 하고 LOD 는 실제 카메라 거리로 고른다 (화면과 같은 LOD).
        /// 컬링 결과가 화면 패스와 같은 버퍼를 쓰므로 끝에서 _culledFrame 을 무효화해
        /// 이어지는 Render() 가 카메라 기준으로 다시 컬링하게 한다.
        /// 호출 전에 대상 FBO·뷰포트·깊이 클리어, 깊이 테스트 켬, 블렌드·컬링 끔이 되어 있어야 한다.
        /// </summary>
        /// <param name="sunDir">해를 향하는 방향</param>
        /// <param name="filter">All = 전부, StaticOnly = 바람 안 받는 LOD 만, DynamicOnly = 바람 받는 LOD 만 (WindLodMask 기준)</param>
        /// <param name="groupCount">DynamicOnly 에서 인스턴스를 나눌 묶음 수 (1 = 나누지 않음)</param>
        /// <param name="group">이번에 그릴 묶음 번호 (인스턴스 번호 % groupCount)</param>
        /// <param name="lodBias">거리로 고른 메시 LOD 에 더할 값 (0 = 추가 없음). 마지막 메시 LOD 에서 멈추므로 그림자가 빠지지는 않는다.</param>
        /// <param name="wind">false 면 이 캐스케이드의 그림자는 바람에 흔들리지 않는다 (정점 셰이더의 바람 계산을 건너뜀). 먼 캐스케이드용.</param>
        /// <param name="impostorOnly">true 면 거리와 상관없이 모든 나무를 임포스터로 그린다 (나무마다 삼각형 두 개). 텍셀이 굵은 먼 캐스케이드용.</param>
        public void RenderShadow(Matrix4x4f lightVP, Vertex3f camPos, Vertex3f sunDir, float time,
            Vertex4f windFlow, float windStrength,
            TreeShadowFilter filter = TreeShadowFilter.All, int groupCount = 1, int group = 0, int lodBias = 0,
            bool wind = true, bool impostorOnly = false)
        {
            if (!_isReady) return;

            CullCore(lightVP, camPos, shadow: true, filter: filter, groupCount: groupCount, group: group, lodBias: lodBias, impostorOnly: impostorOnly);
            BindAllSsbo(_frame % STATS_RING);

            Gl.BindVertexArray(_atlas.VAO);
            Gl.BindBuffer(BufferTarget.DrawIndirectBuffer, _commandBuffer);

            Gl.ActiveTexture(TextureUnit.Texture0 + TreeWindInstancedShader.LEAF_TEXTURE_UNIT);
            Gl.BindTexture(TextureTarget.Texture2dArray, _leafArray.TextureId);

            int cmdSize = Marshal.SizeOf(typeof(DrawElementsIndirectCommand));
            int shadowWindMask = wind ? WindLodMask : 0;   // 0 = 모든 LOD 바람 없음 (컬링의 정적/동적 필터는 원래 WindLodMask 를 쓴다)

            // 줄기: [0, G)
            _barkShadowShader.Bind();
            _barkShadowShader.UploadPass();
            _barkShadowShader.UploadVP(lightVP);
            _barkShadowShader.UploadTime(time);
            _barkShadowShader.UploadWind(windFlow, windStrength);
            _barkShadowShader.UploadWindLodMask(shadowWindMask);
            Gl.MultiDrawElementsIndirect(PrimitiveType.Triangles, DrawElementsType.UnsignedInt,
                IntPtr.Zero, _groupCount, cmdSize);

            // 잎: [G, 2G) — 알파 테스트
            _leafShadowShader.Bind();
            _leafShadowShader.UploadPass();
            _leafShadowShader.UploadVP(lightVP);
            _leafShadowShader.UploadTime(time);
            _leafShadowShader.UploadWind(windFlow, windStrength);
            _leafShadowShader.UploadWindLodMask(shadowWindMask);
            _leafShadowShader.UploadMipAlphaScale(MIP_ALPHA_SCALE);
            Gl.MultiDrawElementsIndirect(PrimitiveType.Triangles, DrawElementsType.UnsignedInt,
                new IntPtr(_groupCount * cmdSize), _groupCount, cmdSize);
            _leafShadowShader.Unbind();

            // 임포스터: [2G, 2G + S)
            if (HasImpostor) DrawShadowImpostors(lightVP, camPos, sunDir, impostorOnly ? 0f : SHADOW_IMPOSTOR_PUSH, cmdSize);

            Gl.BindVertexArray(0);
            Gl.BindBuffer(BufferTarget.DrawIndirectBuffer, 0);
            Gl.BindTexture(TextureTarget.Texture2dArray, 0);
            Gl.ActiveTexture(TextureUnit.Texture0);
        }

        /// <summary>
        /// 숲을 그린다. 상태: DepthTest 켬, Blend 끔, CullFace 끔 (호출 측에서 복구).
        /// </summary>
        public void Render(Matrix4x4f vp, Matrix4x4f view, Vertex3f camPos, float time,
            Vertex4f windFlow, float windStrength, Vertex3f sunDir)
        {
            if (!_isReady) return;

            if (!_msaaChecked)
            {
                // G버퍼 출력: A2C 사용 안 함.
                //   MRT 에서 A2C 는 location 0 (albedo) 의 알파를 덮임으로 쓰는데, 그 자리는 금속도(0)라
                //   켜면 잎이 전부 사라진다. 셰이더에서도 A2C 분기를 뺐다 (알파 테스트만).
                Gl.Get(GetPName.Samples, out int samples);
                AlphaToCoverage = false;
                _msaaChecked = true;
                Console.WriteLine($"[TreeForest] MSAA samples = {samples} → G버퍼 출력이라 Alpha-to-Coverage 미사용");
            }

            BufferTarget ssbo = BufferTarget.ShaderStorageBuffer;

            // ── ①② 초기화 + 컬링 (이번 프레임에 Cull() 을 이미 불렀으면 건너뜀) ──
            if (_culledFrame != _frame) Cull(vp, camPos);

            // 드로우도 SSBO(0 인스턴스, 2 수종 …)를 쓴다. Cull 과 Render 사이에 다른 패스(지형 등)가
            // 바인딩을 바꿨을 수 있으므로 다시 묶는다.
            BindAllSsbo(_frame % STATS_RING);

            // ── ③ 드로우 (MDI 2회) ────────────────────────────────────
            Gl.Enable(EnableCap.DepthTest);
            Gl.Disable(EnableCap.Blend);
            Gl.Disable(EnableCap.CullFace);     // 잎 양면 · 기존 한 그루 모드와 동일

            Gl.BindVertexArray(_atlas.VAO);
            Gl.BindBuffer(BufferTarget.DrawIndirectBuffer, _commandBuffer);

            Gl.ActiveTexture(TextureUnit.Texture0 + TreeWindInstancedShader.BARK_TEXTURE_UNIT);
            Gl.BindTexture(TextureTarget.Texture2dArray, _barkArray.TextureId);
            Gl.ActiveTexture(TextureUnit.Texture0 + TreeWindInstancedShader.LEAF_TEXTURE_UNIT);
            Gl.BindTexture(TextureTarget.Texture2dArray, _leafArray.TextureId);

            int cmdSize = Marshal.SizeOf(typeof(DrawElementsIndirectCommand));   // 20

            // 줄기 버킷: [0, G)
            _barkShader.Bind();
            UploadCommon(_barkShader, vp, view, camPos, time, windFlow, windStrength, sunDir, DebugLodColor);
            Gl.MultiDrawElementsIndirect(PrimitiveType.Triangles, DrawElementsType.UnsignedInt,
                IntPtr.Zero, _groupCount, cmdSize);

            // 잎 버킷: [G, 2G)
            if (AlphaToCoverage) Gl.Enable(SAMPLE_ALPHA_TO_COVERAGE);
            _leafShader.Bind();
            UploadCommon(_leafShader, vp, view, camPos, time, windFlow, windStrength, sunDir, DebugLodColor);
            _leafShader.UploadAlphaToCoverage(AlphaToCoverage);
            _leafShader.UploadMipAlphaScale(MIP_ALPHA_SCALE);
            Gl.MultiDrawElementsIndirect(PrimitiveType.Triangles, DrawElementsType.UnsignedInt,
                new IntPtr(_groupCount * cmdSize), _groupCount, cmdSize);
            _leafShader.Unbind();

            // 임포스터 버킷: [2G, 2G + S) — 사각형 VAO, 잎과 같은 알파 처리
            if (HasImpostor)
                DrawImpostors(vp, view, camPos, sunDir, cmdSize);

            if (AlphaToCoverage) Gl.Disable(SAMPLE_ALPHA_TO_COVERAGE);

            // ── 정리 ─────────────────────────────────────────────────
            Gl.BindVertexArray(0);
            Gl.BindBuffer(BufferTarget.DrawIndirectBuffer, 0);
            Gl.ActiveTexture(TextureUnit.Texture0 + TreeWindInstancedShader.LEAF_TEXTURE_UNIT);
            Gl.BindTexture(TextureTarget.Texture2dArray, 0);
            Gl.ActiveTexture(TextureUnit.Texture0 + TreeWindInstancedShader.BARK_TEXTURE_UNIT);
            Gl.BindTexture(TextureTarget.Texture2dArray, 0);
            Gl.ActiveTexture(TextureUnit.Texture0);

            // ── ④ 통계: STATS_RING-1 프레임 전에 쓴 버퍼 읽기 (StatsEnabled 일 때만) ──
            if (_statsEnabled)
            {
                // 다시 켠 직후에는 링 슬롯에 예전 값이 남아 있으므로 STATS_RING-1 프레임을 기다린다
                if (_frame >= STATS_RING - 1 && _statsWarmup >= STATS_RING - 1)
                {
                    int readSlot = (_frame + 1) % STATS_RING;
                    Gl.BindBuffer(ssbo, _statsBuffers[readSlot]);
                    GlBuffers.Read(ssbo, _statsRead, STATS_COUNT);
                    Gl.BindBuffer(ssbo, 0);
                    VisibleCount = (int)_statsRead[0];
                    for (int l = 0; l < MAX_LODS; l++) LodVisibleCounts[l] = (int)_statsRead[1 + l];
                }
                if (_statsWarmup < STATS_RING) _statsWarmup++;
            }
            _frame++;
        }

        /// <summary>
        /// 이번 프레임의 HiZ 를 넘긴다. Render 와 같은 카메라로 만든 것이어야 한다. 창 크기가 바뀌면 텍스처도 바뀌므로 매 프레임 부른다.
        /// ! HiZ 에는 지형과 건물만 넣는다. 나무는 잎 사이가 뚫려 있고 바람에 흔들려서 가리개로 쓸 수 없다
        /// </summary>
        /// <param name="texture">밉마다 가장 먼 깊이를 담은 텍스처 하나 (HierarchyZBuffer.MipChain)</param>
        /// <param name="levels">밉의 수</param>
        public void SetHiZ(uint texture, int levels)
        {
            _hiZTexture = texture;
            _hiZLevels = texture != 0 ? levels : 0;
        }

        /// <summary>
        /// 마지막 Render 가 그린 나무와 삼각형의 수를 GPU 에서 읽는다 (확인용).
        /// ! GPU 가 끝나기를 기다린다. 매 프레임 부르지 않는다
        /// </summary>
        public void ReadDrawnCounts(out int trees, out long triangles)
        {
            trees = 0;
            triangles = 0;
            if (!_isReady) return;

            var commands = new DrawElementsIndirectCommand[_commandTemplate.Length];
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, _commandBuffer);
            GlBuffers.Read(BufferTarget.ShaderStorageBuffer, commands, commands.Length);
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, 0);

            for (int c = 0; c < commands.Length; c++)
            {
                bool isLeaf = c >= _groupCount && c < _groupCount * 2;     // 잎 명령은 줄기 명령과 같은 나무이다
                if (!isLeaf) trees += (int)commands[c].InstanceCount;
                triangles += (long)commands[c].Count / 3 * commands[c].InstanceCount;
            }
        }

        // =================================================================
        //  비공개함수
        // =================================================================

        /// <summary>첫 수종의 전환 거리를 HUD 표시용 속성으로 복사 (NO_LOD → +∞).</summary>
        private void UpdateSwitchDistanceReadout()
        {
            bool has = _species.Length > 0;
            LodSwitchDistances[0] = has && _species[0].Lod1 < NO_LOD ? _species[0].Lod1 : float.PositiveInfinity;
            LodSwitchDistances[1] = has && _species[0].Lod2 < NO_LOD ? _species[0].Lod2 : float.PositiveInfinity;
            LodSwitchDistances[2] = has && _species[0].Lod3 < NO_LOD ? _species[0].Lod3 : float.PositiveInfinity;
        }

        private void CullCore(Matrix4x4f vp, Vertex3f camPos, bool shadow,
            TreeShadowFilter filter = TreeShadowFilter.All, int groupCount = 1, int group = 0, int lodBias = 0, bool impostorOnly = false)
        {
            if (!_isReady) return;

            BufferTarget ssbo = BufferTarget.ShaderStorageBuffer;
            int slot = _frame % STATS_RING;

            // 섀도 패스의 통계는 이어지는 화면 패스가 0 으로 지우므로 모을 필요가 없다
            bool collectStats = _statsEnabled && !shadow;

            // ── ① 명령 · 통계 초기화 ──────────────────────────────────
            Gl.BindBuffer(ssbo, _commandBuffer);
            GlBuffers.SubData(ssbo, _commandTemplate, _commandTemplate.Length);
            if (collectStats)
            {
                Gl.BindBuffer(ssbo, _statsBuffers[slot]);
                GlBuffers.SubData(ssbo, _statsZero, STATS_COUNT);
            }
            Gl.BindBuffer(ssbo, 0);

            // ── ② 컬링 (컴퓨트 1회) ───────────────────────────────────
            BindAllSsbo(slot);

            _cullShader.Bind();
            _cullShader.UploadFrustum(vp);   // 평면 6개를 CPU 에서 한 번만 계산 (스레드마다 하지 않는다)
            _cullShader.UploadViewProj(vp);
            _cullShader.UploadHiZ(_hiZTexture, IsHiZCulled && !shadow ? _hiZLevels : 0);   // 벽 뒤의 나무도 앞마당에 그림자를 드리우므로 섀도 패스에서는 거르지 않는다
            _cullShader.UploadCamPos(camPos);
            _cullShader.UploadInstanceCount(_instances.Length);
            _cullShader.UploadBoundScale(BOUND_SCALE);
            _cullShader.UploadForcedLod(ForcedLod);
            _cullShader.UploadShadowPass(shadow);
            _cullShader.UploadWindLodMask(WindLodMask);
            _cullShader.UploadShadowImpostor(impostorOnly);
            _cullShader.UploadShadowFilter(filter);
            _cullShader.UploadGroup(groupCount, group);
            _cullShader.UploadCollectStats(collectStats);
            _cullShader.UploadShadowLodBias(shadow ? lodBias : 0);   // 화면 패스는 항상 0 (색 렌더링은 거리 기준 LOD 그대로)
            Gl.DispatchCompute(TreeForestCullShader.GroupCount(_instances.Length), 1, 1);

            // 컴퓨트 결과 → 간접 명령 / 정점 속성 / 다음 프레임 BufferSubData·리드백
            Gl.MemoryBarrier(MemoryBarrierMask.CommandBarrierBit
                           | MemoryBarrierMask.VertexAttribArrayBarrierBit
                           | MemoryBarrierMask.ShaderStorageBarrierBit
                           | MemoryBarrierMask.BufferUpdateBarrierBit);

            _culledFrame = shadow ? -1 : _frame;   // 섀도 컬링 결과는 화면 패스가 쓰지 못하므로 Render 에서 다시 컬링하게 한다
        }

        private void BindAllSsbo(int slot)
        {
            BufferTarget ssbo = BufferTarget.ShaderStorageBuffer;
            Gl.BindBufferBase(ssbo, TreeForestCullShader.BINDING_INSTANCES, _instanceBuffer);
            Gl.BindBufferBase(ssbo, TreeForestCullShader.BINDING_VISIBLE, _visibleBuffer);
            Gl.BindBufferBase(ssbo, TreeForestCullShader.BINDING_SPECIES, _speciesBuffer);
            Gl.BindBufferBase(ssbo, TreeForestCullShader.BINDING_GROUPS, _groupBuffer);
            Gl.BindBufferBase(ssbo, TreeForestCullShader.BINDING_COMMANDS, _commandBuffer);
            Gl.BindBufferBase(ssbo, TreeForestCullShader.BINDING_STATS, _statsBuffers[slot]);
        }

        /// <summary>LOD3 임포스터 그리기. DrawIndirectBuffer · SSBO(0, 2) 는 이미 바인딩된 상태.</summary>
        private void DrawImpostors(Matrix4x4f vp, Matrix4x4f view, Vertex3f camPos, Vertex3f sunDir, int cmdSize)
        {
            ImpostorSettings layout = _impostorArray.Settings;

            Gl.BindVertexArray(_quadVao);
            Gl.ActiveTexture(TextureUnit.Texture0 + TreeImpostorShader.ALBEDO_TEXTURE_UNIT);
            Gl.BindTexture(TextureTarget.Texture2dArray, _impostorArray.AlbedoTexture);
            Gl.ActiveTexture(TextureUnit.Texture0 + TreeImpostorShader.NORMAL_TEXTURE_UNIT);
            Gl.BindTexture(TextureTarget.Texture2dArray, _impostorArray.NormalTexture);

            _impostorShader.Bind();
            _impostorShader.UploadVP(vp);
            _impostorShader.UploadClipDepth(ClipDepth);
            _impostorShader.UploadCamPos(camPos);
            _impostorShader.UploadView(view);
            _impostorShader.UploadSunDir(sunDir);
            _impostorShader.UploadDebugLodColor(DebugLodColor);
            _impostorShader.UploadAlphaToCoverage(AlphaToCoverage);
            _impostorShader.UploadMipAlphaScale(MIP_ALPHA_SCALE);
            _impostorShader.UploadLayout(layout.YawCount, layout.PitchCount, layout.PitchMinDeg, layout.PitchMaxDeg);

            Gl.MultiDrawElementsIndirect(PrimitiveType.Triangles, DrawElementsType.UnsignedInt,
                new IntPtr(_groupCount * 2 * cmdSize), _speciesCount, cmdSize);

            _impostorShader.Unbind();
            Gl.ActiveTexture(TextureUnit.Texture0 + TreeImpostorShader.NORMAL_TEXTURE_UNIT);
            Gl.BindTexture(TextureTarget.Texture2dArray, 0);
            Gl.ActiveTexture(TextureUnit.Texture0 + TreeImpostorShader.ALBEDO_TEXTURE_UNIT);
            Gl.BindTexture(TextureTarget.Texture2dArray, 0);
        }

        /// <summary>LOD3 임포스터를 해를 향해 세워 섀도맵에 그린다. DrawIndirectBuffer · SSBO(0, 2) 는 이미 바인딩된 상태.</summary>
        private void DrawShadowImpostors(Matrix4x4f lightVP, Vertex3f camPos, Vertex3f sunDir, float push, int cmdSize)
        {
            ImpostorSettings layout = _impostorArray.Settings;

            Gl.BindVertexArray(_quadVao);
            Gl.ActiveTexture(TextureUnit.Texture0 + TreeImpostorShader.ALBEDO_TEXTURE_UNIT);
            Gl.BindTexture(TextureTarget.Texture2dArray, _impostorArray.AlbedoTexture);

            _impostorShadowShader.Bind();
            _impostorShadowShader.UploadVP(lightVP);
            _impostorShadowShader.UploadCamPos(camPos + sunDir * SHADOW_IMPOSTOR_SUN);
            _impostorShadowShader.UploadShadowPush(push);
            _impostorShadowShader.UploadMipAlphaScale(MIP_ALPHA_SCALE);
            _impostorShadowShader.UploadLayout(layout.YawCount, layout.PitchCount, layout.PitchMinDeg, layout.PitchMaxDeg);

            Gl.MultiDrawElementsIndirect(PrimitiveType.Triangles, DrawElementsType.UnsignedInt,
                new IntPtr(_groupCount * 2 * cmdSize), _speciesCount, cmdSize);

            _impostorShadowShader.Unbind();
            Gl.BindTexture(TextureTarget.Texture2dArray, 0);
            Gl.ActiveTexture(TextureUnit.Texture0 + TreeWindInstancedShader.LEAF_TEXTURE_UNIT);
        }

        private void UploadCommon(TreeWindInstancedShader shader, Matrix4x4f vp, Matrix4x4f view, Vertex3f camPos, float time,
            Vertex4f windFlow, float windStrength, Vertex3f sunDir, bool debugLodColor)
        {
            shader.UploadPass();
            shader.UploadVP(vp);
            shader.UploadClipDepth(ClipDepth);
            shader.UploadCamPos(camPos);
            shader.UploadView(view);
            shader.UploadTime(time);
            shader.UploadWind(windFlow, windStrength);
            shader.UploadSunDir(sunDir);
            shader.UploadDebugLodColor(debugLodColor);
            shader.UploadWindLodMask(WindLodMask);
        }

        // =================================================================
        //  정적함수
        // =================================================================

        private static float SwitchDistance(float treeHeight, float focalLength, int viewportHeight, float pixels)
            => pixels > 0f ? treeHeight * focalLength * viewportHeight / (2f * pixels) : NO_LOD;

        private static string FormatDistance(float d) => float.IsInfinity(d) ? "∞" : $"{d:F1}m";
    }
}