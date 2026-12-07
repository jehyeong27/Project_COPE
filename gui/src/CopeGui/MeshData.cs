using System.Globalization;           // 소수점 파싱을 문화권(콤마/점) 영향 없이 하기 위해
using System.IO;                      // File, Path — WPF 프로젝트는 암시적 using에서 System.IO를 빼므로 직접 추가
using System.Numerics;                // Vector3: UI와 무관한 순수 수학 벡터 타입

namespace CopeGui;

// ※ 이 파일은 UI(WPF)를 전혀 모른다. → "데이터/로직"과 "화면"을 분리하는 연습.
//    그래서 백그라운드 스레드에서 자유롭게 다룰 수 있다 (WPF 객체는 만든 스레드에서만 접근 가능).

// 메쉬 데이터 = 정점 좌표 목록 + 삼각형 인덱스 목록 (3개씩 묶여 삼각형 하나)
public sealed class MeshData
{
    public List<Vector3> Positions { get; } = new();   // 정점 좌표들
    public List<int> Indices { get; } = new();         // 삼각형을 이루는 정점 번호들 (길이 = 삼각형 수 × 3)

    // 확장자를 보고 알맞은 파서로 분기하는 진입점
    public static MeshData Load(string path)
    {
        string ext = Path.GetExtension(path).ToLowerInvariant();   // ".OBJ" → ".obj"
        MeshData mesh = ext switch                                  // C# switch 식: 값에 따라 분기
        {
            ".obj" => LoadObj(path),
            ".stl" => LoadStl(path),
            _ => throw new NotSupportedException($"지원하지 않는 메쉬 형식: {ext}"),
        };
        mesh.Normalize();                                           // 크기/위치를 화면에 맞게 정규화
        return mesh;
    }

    // ---------- OBJ (텍스트) ----------
    private static MeshData LoadObj(string path)
    {
        var mesh = new MeshData();
        foreach (string raw in File.ReadLines(path))               // 한 줄씩 읽기 (메모리 절약)
        {
            string[] t = raw.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries); // 공백 기준 토큰화
            if (t.Length == 0) continue;                            // 빈 줄 건너뛰기

            if (t[0] == "v")                                        // "v x y z" = 정점
            {
                mesh.Positions.Add(new Vector3(F(t[1]), F(t[2]), F(t[3])));
            }
            else if (t[0] == "f")                                   // "f a b c [d…]" = 면 (다각형일 수 있음)
            {
                // "3/1/2" 같은 형식에서 맨 앞 정점 번호만 사용. OBJ는 1부터 세므로 -1, 음수는 뒤에서부터 센다
                int[] idx = t.Skip(1).Select(s =>
                {
                    int i = int.Parse(s.Split('/')[0], CultureInfo.InvariantCulture);
                    return i > 0 ? i - 1 : mesh.Positions.Count + i;
                }).ToArray();

                for (int k = 1; k + 1 < idx.Length; k++)            // 다각형을 부채꼴(fan)로 삼각형 분할
                {
                    mesh.Indices.Add(idx[0]);
                    mesh.Indices.Add(idx[k]);
                    mesh.Indices.Add(idx[k + 1]);
                }
            }
        }
        return mesh;
    }

    // ---------- STL (바이너리 또는 ASCII) ----------
    private static MeshData LoadStl(string path)
    {
        var mesh = new MeshData();
        var lookup = new Dictionary<Vector3, int>();                // STL은 정점을 공유하지 않으므로 같은 좌표를 하나로 합침(welding)

        void AddVertex(Vector3 v)                                   // 로컬 함수: 이 메서드 안에서만 쓰는 헬퍼
        {
            if (!lookup.TryGetValue(v, out int i))                  // 처음 보는 좌표면
            {
                i = mesh.Positions.Count;                           // 새 번호 부여
                mesh.Positions.Add(v);
                lookup[v] = i;
            }
            mesh.Indices.Add(i);                                    // 삼각형 인덱스에 추가
        }

        byte[] bytes = File.ReadAllBytes(path);
        // 바이너리 STL 크기 = 80(헤더) + 4(삼각형 수) + 50 × 삼각형 수. 이 공식이 맞으면 바이너리로 판단
        if (bytes.Length >= 84 && 84 + 50L * BitConverter.ToUInt32(bytes, 80) == bytes.Length)
        {
            uint count = BitConverter.ToUInt32(bytes, 80);
            for (int t = 0; t < count; t++)
            {
                int o = 84 + t * 50 + 12;                           // 각 삼각형 레코드에서 법선(12바이트) 다음이 정점 3개
                for (int v = 0; v < 3; v++, o += 12)
                    AddVertex(new Vector3(BitConverter.ToSingle(bytes, o),
                                          BitConverter.ToSingle(bytes, o + 4),
                                          BitConverter.ToSingle(bytes, o + 8)));
            }
        }
        else                                                        // 아니면 ASCII STL: "vertex x y z" 줄만 읽으면 됨
        {
            foreach (string raw in File.ReadLines(path))
            {
                string[] t = raw.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (t.Length == 4 && t[0] == "vertex")
                    AddVertex(new Vector3(F(t[1]), F(t[2]), F(t[3])));
            }
        }
        return mesh;
    }

    // 모델 중심을 원점으로 옮기고 가장 긴 변이 2가 되도록 축소/확대 → 카메라 위치를 고정해도 항상 잘 보임
    private void Normalize()
    {
        if (Positions.Count == 0) throw new InvalidDataException("정점이 없는 메쉬입니다.");
        Vector3 min = Positions.Aggregate(Vector3.Min);             // 바운딩 박스 최소점
        Vector3 max = Positions.Aggregate(Vector3.Max);             // 바운딩 박스 최대점
        Vector3 center = (min + max) / 2;
        Vector3 size = max - min;
        float scale = 2f / MathF.Max(size.X, MathF.Max(size.Y, MathF.Max(size.Z, 1e-6f)));
        for (int i = 0; i < Positions.Count; i++)
            Positions[i] = (Positions[i] - center) * scale;
    }

    // "처리하기" 예시: 라플라시안 스무딩 — 각 정점을 이웃 정점들의 평균 쪽으로 조금씩 당겨 표면을 매끄럽게
    public MeshData Smooth(float lambda = 0.5f)
    {
        var neighbors = new HashSet<int>[Positions.Count];          // 정점별 이웃 정점 집합
        for (int i = 0; i < neighbors.Length; i++) neighbors[i] = new HashSet<int>();

        for (int t = 0; t < Indices.Count; t += 3)                  // 삼각형의 세 변으로 이웃 관계 구성
        {
            int a = Indices[t], b = Indices[t + 1], c = Indices[t + 2];
            neighbors[a].Add(b); neighbors[a].Add(c);
            neighbors[b].Add(a); neighbors[b].Add(c);
            neighbors[c].Add(a); neighbors[c].Add(b);
        }

        var result = new MeshData();                                // 원본은 건드리지 않고 새 결과를 만든다 (불변성)
        for (int i = 0; i < Positions.Count; i++)
        {
            Vector3 p = Positions[i];
            if (neighbors[i].Count > 0)
            {
                Vector3 avg = neighbors[i].Aggregate(Vector3.Zero, (s, n) => s + Positions[n]) / neighbors[i].Count;
                p += lambda * (avg - p);                            // 평균 방향으로 lambda 비율만큼 이동
            }
            result.Positions.Add(p);
        }
        result.Indices.AddRange(Indices);                           // 연결 구조(위상)는 그대로
        return result;
    }

    // 문화권 무관 float 파싱 (독일어 윈도우 등에서 "1.5"가 깨지는 것 방지)
    private static float F(string s) => float.Parse(s, CultureInfo.InvariantCulture);
}
