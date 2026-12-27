using System;
using System.Collections.Generic;
using System.IO;

namespace Terrain.Edit
{
    /// <summary>
    /// 존 편집 메모리 저장소. 존 좌표별 ZoneEditData 를 보관하고 편집 델타의 최종 권한을 가진다.
    ///
    /// ┌ 규칙 ──────────────────────────────────────────────────────┐
    /// │ · 메모리에 있으면 메모리 것, 없으면 .edit 파일 것을 쓴다  │
    /// │ · 실행 중에는 항목을 지우지 않는다 (존당 약 264KB)        │
    /// │   → 메모리에 없는 존은 이번 실행에서 편집한 적이 없으므로 │
    /// │     파일이 바뀌는 중일 수 없다 (버전 번호 불필요)         │
    /// └────────────────────────────────────────────────────────────┘
    ///
    /// 스레드 : _entries 는 메인 스레드 전용.
    ///          _filesAtStartup 은 생성자에서만 채우고 이후 불변 → 백그라운드에서 읽어도 안전.
    /// </summary>
    public sealed class ZoneEditStore
    {
        // ── 상수 ─────────────────────────────────────────────────────

        private const string FILE_PATTERN = "*" + ZoneEditFile.FILE_EXT;    // 편집 파일 검색 패턴

        // ── 멤버 ─────────────────────────────────────────────────────

        private readonly string _folder;                                    // 편집 폴더 경로
        private readonly Dictionary<(int, int), ZoneEditData> _entries
            = new Dictionary<(int, int), ZoneEditData>();                   // 메모리 편집 데이터 (메인 전용)
        private readonly HashSet<(int, int)> _filesAtStartup
            = new HashSet<(int, int)>();                                    // 시작 시 파일이 있던 존 (불변)

        // ── 속성 ─────────────────────────────────────────────────────

        /// <summary>편집 폴더 경로.</summary>
        public string Folder => _folder;

        /// <summary>메모리에 있는 편집 존 수.</summary>
        public int Count => _entries.Count;

        /// <summary>시작 시 파일이 있던 편집 존 수.</summary>
        public int FileCountAtStartup => _filesAtStartup.Count;

        /// <summary>메모리 편집 데이터 전체 (순회용, 메인 스레드 전용).</summary>
        public Dictionary<(int, int), ZoneEditData>.ValueCollection Entries => _entries.Values;

        // ── 생성자 ───────────────────────────────────────────────────

        /// <summary>편집 폴더를 준비(없으면 생성)하고 기존 .edit 파일을 스캔한다.</summary>
        /// <param name="folder">편집 폴더</param>
        public ZoneEditStore(string folder)
        {
            _folder = folder;
            ScanFolder();
        }

        // ── 공개 함수 ────────────────────────────────────────────────

        /// <summary>시작 시 이 존의 파일이 있었는지. 스레드 안전 (불변 집합).</summary>
        public bool HasFileAtStartup(int zx, int zy)
        {
            return _filesAtStartup.Contains((zx, zy));
        }

        /// <summary>메모리 편집 데이터를 찾는다. 메인 스레드 전용.</summary>
        public bool TryGet(int zx, int zy, out ZoneEditData data)
        {
            return _entries.TryGetValue((zx, zy), out data);
        }

        /// <summary>메모리 편집 데이터를 찾고, 없으면 0 델타로 새로 만든다. 첫 편집 시 호출.</summary>
        public ZoneEditData GetOrCreate(int zx, int zy)
        {
            if (_entries.TryGetValue((zx, zy), out var data)) return data;

            data = new ZoneEditData(zx, zy);
            _entries[(zx, zy)] = data;
            return data;
        }

        /// <summary>
        /// 파일에서 읽은 델타를 메모리에 등록한다. 로드 업로드 시 호출.
        /// 이미 메모리에 있으면 등록하지 않고 기존 것을 반환한다 (메모리 우선).
        /// 새로 등록한 항목은 저장 필요 표시가 꺼진 상태다 (파일과 같은 내용이므로).
        /// </summary>
        public ZoneEditData RegisterFromFile(int zx, int zy, float[] delta)
        {
            if (_entries.TryGetValue((zx, zy), out var existing)) return existing;

            var data = new ZoneEditData(zx, zy, delta);
            _entries[(zx, zy)] = data;
            return data;
        }

        // ── 비공개 함수 ──────────────────────────────────────────────

        /// <summary>폴더를 만들고 *.edit 파일 이름에서 존 좌표를 모은다. 생성자에서만 호출.</summary>
        private void ScanFolder()
        {
            try
            {
                Directory.CreateDirectory(_folder);

                foreach (string file in Directory.GetFiles(_folder, FILE_PATTERN))
                {
                    if (ZoneEditFile.TryParseKey(file, out int zx, out int zy))
                        _filesAtStartup.Add((zx, zy));
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Console.WriteLine($"[ZoneEditStore] 편집 폴더 스캔 실패: {_folder}  {ex.Message}");
            }
        }
    }
}