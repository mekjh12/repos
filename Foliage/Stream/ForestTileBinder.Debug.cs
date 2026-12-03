using Common;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using Terrain.Streamer;

namespace Foliage
{
	/// <summary>
	/// ForestTileBinder 의 측정(Stat*)·진단 코드. 동작에는 영향을 주지 않는다.
	/// 본체(ForestTileBinder.cs)는 Stat* 카운터를 직접 올리고, 아래 함수들을 호출만 한다.
	/// </summary>
	public sealed partial class ForestTileBinder
	{
		// =================================================================
		//  상수
		// =================================================================

		private const int MAX_FAIL_LOGS = 40;   // 진단 (임시): 실패 로그 전체 상한 (타일당 첫 실패 1줄)

		// =================================================================
		//  멤버변수
		// =================================================================

		private readonly Stopwatch _statWatch = new Stopwatch();                    // Update() 한 번의 소요 시간 측정용
		private readonly HashSet<TreeTile> _failLogged = new HashSet<TreeTile>();   // 실패 로그를 이미 찍은 타일 (타일당 첫 실패만 기록)
		private int _failLogCount;                                                  // 지금까지 찍은 실패 로그 수 (MAX_FAIL_LOGS 까지)
		private bool _noSlotLogged;                                                 // "빈 슬롯 없음" 을 이미 알렸는가 (Clear 후 다시 알림)

		// =================================================================
		//  속성 (측정) : 매 Update() 시작 때 0 으로 초기화
		// =================================================================

		/// <summary>이번 프레임 Update() 소요 시간 [ms]</summary>
		public double StatUpdateMs { get; private set; }
		/// <summary>이번 프레임 TryBake 호출 수 (새 굽기 + 다시 굽기)</summary>
		public int StatTryBake { get; private set; }
		/// <summary>이번 프레임 TryBake 실패 수</summary>
		public int StatFail { get; private set; }
		/// <summary>실패 중 중심점(h0) 높이가 없던 경우</summary>
		public int StatFailCenter { get; private set; }
		/// <summary>실패 중 중심점은 있고 주변 측정점만 없던 경우</summary>
		public int StatFailEdge { get; private set; }
		/// <summary>이번 프레임 TryBake 안의 SampleHeight 호출 수</summary>
		public int StatSamples { get; private set; }
		/// <summary>이번 프레임 사전 검사의 SampleHeight 호출 수</summary>
		public int StatPrecheckSamples { get; private set; }
		/// <summary>이번 프레임 SampleZoneHeight 호출 수 (HasZoneHeightAtCenter)</summary>
		public int StatZoneSamples { get; private set; }
		/// <summary>사전 검사에서 걸러진 타일 수 (TryBake 안 함)</summary>
		public int StatSkipPrecheck { get; private set; }
		/// <summary>재시도 대기 중이라 건너뛴 타일 수</summary>
		public int StatSkipBackoff { get; private set; }
		/// <summary>이번 프레임 성공한 새 굽기 수</summary>
		public int StatBaked { get; private set; }
		/// <summary>이번 프레임 성공한 다시 굽기 수</summary>
		public int StatRebaked { get; private set; }

		// =================================================================
		//  함수
		// =================================================================

		/// <summary>Update() 맨 앞: 카운터를 0 으로 되돌리고 시간 재기를 시작한다.</summary>
		private void StatBegin()
		{
			_statWatch.Restart();
			StatTryBake = StatFail = StatFailCenter = StatFailEdge = 0;
			StatSamples = StatPrecheckSamples = StatZoneSamples = 0;
			StatSkipPrecheck = StatSkipBackoff = StatBaked = StatRebaked = 0;
		}

		/// <summary>Update() 맨 끝: 이번 프레임 결과를 기록한다.</summary>
		private void StatEnd(int baked)
		{
			StatBaked = baked;
			StatUpdateMs = _statWatch.Elapsed.TotalMilliseconds;
		}

		/// <summary>TryBake 실패 한 건: 실패 수를 올리고, 타일마다 첫 실패는 로그로 남긴다.</summary>
		private void StatBakeFail(TreeTile tile, int index, float x, float y, float r,
			float? h0, float? h1, float? h2, float? h3, float? h4)
		{
			StatFail++;
			if (!h0.HasValue) StatFailCenter++;
			else StatFailEdge++;
			LogFirstFail(tile, index, x, y, r, h0, h1, h2, h3, h4);
		}

		/// <summary>빈 슬롯이 없을 때 한 번만 알린다 (Clear 후 다시 한 번).</summary>
		private void LogNoSlot()
		{
			if (_noSlotLogged) return;
			_noSlotLogged = true;
			Console.WriteLine("[ForestBinder] 빈 슬롯 없음");
		}

		/// <summary>Clear() 에서 부른다: 진단 상태를 처음으로.</summary>
		private void ClearDebug()
		{
			_failLogged.Clear();
			_failLogCount = 0;
			_noSlotLogged = false;
		}

		/// <summary>
		/// 타일마다 첫 실패 1줄만 찍는다 (전체 MAX_FAIL_LOGS 줄 상한).
		/// 존로컬 = 존 안의 좌표, 경계거리 = 가장 가까운 존 경계까지 [m].
		/// 빠진 측정점이 중심점과 같은 존이면 '같은존' → 로드된 존 안에서 SampleHeight 가 null (샘플러 문제 의심).
		/// 다른 존이면 '다른존' → 옆 존이 아직 없음 (로드 범위 문제).
		/// 존 격자는 원점 0 기준으로 정렬돼 있다고 본다.
		/// </summary>
		private void LogFirstFail(TreeTile tile, int index, float x, float y, float r,
			float? h0, float? h1, float? h2, float? h3, float? h4)
		{
			if (_failLogCount >= MAX_FAIL_LOGS || !_failLogged.Add(tile)) return;
			_failLogCount++;

			float zone = Constants.TERRAIN_ZONE_SIZE;
			float lx = x - tile.OriginX, ly = y - tile.OriginY;
			float zx = Mod(x, zone), zy = Mod(y, zone);
			float edge = Math.Min(Math.Min(zx, zone - zx), Math.Min(zy, zone - zy));

			string miss = "";
			if (!h0.HasValue) miss += " 중심";
			if (!h1.HasValue) miss += " +X";
			if (!h2.HasValue) miss += " -X";
			if (!h3.HasValue) miss += " +Y";
			if (!h4.HasValue) miss += " -Y";

			// 빠진 첫 측정점이 중심점과 같은 존인가
			string sameZone = "-";
			if (h0.HasValue)
			{
				float mx = x, my = y;
				if (!h1.HasValue) mx = x + r;
				else if (!h2.HasValue) mx = x - r;
				else if (!h3.HasValue) my = y + r;
				else my = y - r;
				bool same = ZoneIndex(mx, zone) == ZoneIndex(x, zone) && ZoneIndex(my, zone) == ZoneIndex(y, zone);
				sameZone = same ? "같은존" : "다른존";
			}

			Console.WriteLine(
				$"[ForestFail] 타일({tile.Tx},{tile.Ty}) 나무 {index}/{tile.Count}  " +
				$"월드({x:F1},{y:F1})  타일로컬({lx:F2},{ly:F2})  존로컬({zx:F2},{zy:F2})/{zone:F0}  " +
				$"경계거리 {edge:F2}m  r={r:F2}  없음[{miss} ]  {sameZone}");
		}

		// =================================================================
		//  정적함수
		// =================================================================

		private static float Mod(float v, float m)
		{
			float a = v % m;
			return a < 0f ? a + m : a;
		}

		private static int ZoneIndex(float v, float zone) => (int)Math.Floor(v / zone);
	}
}