using System;

namespace Terrain.Streamer
{
	/// <summary>
	/// TreeStreamer 의 캐릭터·NPC 충돌 질의. 물리 엔진과 무관하게 타일마다 붙은 <see cref="TreeCollisionIndex"/> 를 읽는다.
	/// 메인 스레드 전용. 질의 중 할당이 없다.
	/// 나무 = 세운 원기둥 (수평 반지름 = 줄기 반지름 × 스케일, 세로 = [밑동 높이, 밑동 높이 + 나무 높이 × 스케일]).
	/// 데이터가 없는 곳 (타일 미로딩, 아직 굽지 않음, 수종 표 없음) 은 충돌이 없다.
	/// </summary>
	public sealed partial class TreeStreamer
	{
		// =================================================================
		//  상수
		// =================================================================

		private const int RESOLVE_ITERATIONS = 3;              // 여러 그루에 끼었을 때 되풀이하는 횟수
		private const float TWO_PI_OVER_256 = (float)(Math.PI * 2.0 / 256.0);   // yaw 바이트 → 라디안

		// =================================================================
		//  멤버변수
		// =================================================================

		private TreeCollisionSpecies _collisionSpecies;        // 충돌용 수종 표. null 이면 충돌 없음 (숲 불러오기가 설정)

		// =================================================================
		//  속성
		// =================================================================

		/// <summary>충돌용 수종 표 (null = 충돌 없음)</summary>
		public TreeCollisionSpecies CollisionSpecies => _collisionSpecies;

		// =================================================================
		//  공개함수
		// =================================================================

		/// <summary>충돌용 수종 표를 설정한다 (ForestLoader). null 이면 충돌을 끈다.</summary>
		public void SetCollisionSpecies(TreeCollisionSpecies species)
		{
			_collisionSpecies = species;
		}

		/// <summary>
		/// 캐릭터(세운 원기둥)를 나무 밖으로 민다. 메인 스레드에서 이동한 뒤에 부른다.
		/// 속도 처리는 호출 쪽: 부딪혔으면 법선 방향 속도 성분을 지운다.
		/// </summary>
		/// <param name="x">캐릭터 월드 X [m]</param>
		/// <param name="y">캐릭터 월드 Y [m]</param>
		/// <param name="footZ">발 높이 [m]. NaN 이면 높이 검사를 건너뛴다 (평면 판정)</param>
		/// <param name="height">캐릭터 키 [m]</param>
		/// <param name="radius">캐릭터 반지름 [m]</param>
		/// <param name="hit">결과. 부딪히지 않았으면 위치는 입력 그대로</param>
		/// <returns>한 그루라도 밀어냈으면 true</returns>
		public bool ResolveCircle(float x, float y, float footZ, float height, float radius, out TreeCollisionHit hit)
		{
			hit = default(TreeCollisionHit);
			hit.X = x;
			hit.Y = y;

			TreeCollisionSpecies sp = _collisionSpecies;
			if (sp == null || sp.MaxTreeRadius <= 0f) return false;

			float reach = radius + sp.MaxTreeRadius;
			bool checkHeight = !float.IsNaN(footZ);

			for (int iter = 0; iter < RESOLVE_ITERATIONS; iter++)
			{
				int before = hit.Count;

				// 지금 위치에서 reach 안에 걸치는 타일 (1~4개)
				GetTileCoord(hit.X - reach, hit.Y - reach, out int tx0, out int ty0);
				GetTileCoord(hit.X + reach, hit.Y + reach, out int tx1, out int ty1);

				for (int ty = ty0; ty <= ty1; ty++)
					for (int tx = tx0; tx <= tx1; tx++)
					{
						if (!TryGetTile((tx, ty), out TreeTile tile)) continue;
						TreeCollisionIndex idx = tile.Collision;
						if (idx == null || !idx.Ready) continue;

						ResolveInTile(sp, tile, idx, footZ, height, radius, reach, checkHeight, ref hit);
					}

				if (hit.Count == before) break;   // 더 밀 것이 없으면 끝
			}
			return hit.Count > 0;
		}

		// =================================================================
		//  비공개함수
		// =================================================================

		/// <summary>타일 하나의 셀 (최대 2×2) 안 나무를 검사하며 hit 위치를 밀어낸다.</summary>
		private static void ResolveInTile(TreeCollisionSpecies sp, TreeTile tile, TreeCollisionIndex idx,
			float footZ, float height, float radius, float reach, bool checkHeight, ref TreeCollisionHit hit)
		{
			float localX = hit.X - tile.OriginX;
			float localY = hit.Y - tile.OriginY;

			int cx0 = idx.CellCoord(localX - reach), cx1 = idx.CellCoord(localX + reach);
			int cy0 = idx.CellCoord(localY - reach), cy1 = idx.CellCoord(localY + reach);

			for (int cy = cy0; cy <= cy1; cy++)
				for (int cx = cx0; cx <= cx1; cx++)
				{
					int cell = cy * TreeCollisionIndex.CELLS_PER_SIDE + cx;
					int end = idx.CellStart[cell + 1];
					for (int p = idx.CellStart[cell]; p < end; p++)
					{
						int s = idx.Species[p];
						int r = sp.DataToRenderer[s];
						float trunk = sp.TrunkRadius[r];
						if (trunk <= 0f) continue;                               // 측정 실패 수종 = 충돌 없음

						float baseZ = idx.BaseZ[p];
						if (float.IsNaN(baseZ)) continue;

						float scale = sp.ScaleOf(r, idx.ScaleByte[p] * (1f / 255f));

						// 세로 구간이 안 겹치면 건너뜀 (캐릭터가 나무 밑동보다 높거나 꼭대기보다 높을 때)
						if (checkHeight)
						{
							float top = baseZ + sp.TreeHeight[r] * scale;
							if (footZ >= top || footZ + height <= baseZ) continue;
						}

						// 줄기 중심 (오프셋이 있으면 yaw 로 돌린다)
						float treeX = tile.OriginX + idx.LocalX[p];
						float treeY = tile.OriginY + idx.LocalY[p];
						float ox = sp.TrunkOffsetX[r], oy = sp.TrunkOffsetY[r];
						if (ox != 0f || oy != 0f)
						{
							float yaw = idx.YawByte[p] * TWO_PI_OVER_256;
							float c = (float)Math.Cos(yaw), sn = (float)Math.Sin(yaw);
							treeX += (ox * c - oy * sn) * scale;
							treeY += (ox * sn + oy * c) * scale;
						}

						float minDist = radius + trunk * scale;
						float dx = hit.X - treeX, dy = hit.Y - treeY;
						float d2 = dx * dx + dy * dy;
						if (d2 >= minDist * minDist) continue;

						float d = (float)Math.Sqrt(d2);
						float nx, ny;
						if (d < 1e-5f) { nx = 1f; ny = 0f; d = 0f; }             // 정확히 겹치면 +X 로 민다
						else { nx = dx / d; ny = dy / d; }

						float pen = minDist - d;
						hit.X += nx * pen;
						hit.Y += ny * pen;
						hit.Count++;
						if (pen > hit.Penetration)
						{
							hit.Penetration = pen;
							hit.NormalX = nx;
							hit.NormalY = ny;
						}
					}
				}
		}
	}
}