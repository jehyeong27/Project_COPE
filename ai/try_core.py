import ctypes

# 1. C#이 쓴 것과 똑같은 DLL 파일을 연다
lib = ctypes.CDLL(r"D:\Project_COPE\core\build\bin\Release\cope_core.dll")

# 2. 먼저 쉬운 함수로 연결 확인: core.cpp의 cope_version()
lib.cope_version.restype = ctypes.c_char_p # "이 함수는 글자를 돌려준다"고 알려줌
print(lib.cope_version())                   # b'0.1.0'이 나오면 연결 성공

# 3. 점 2개짜리 작은 사진을 숫자로 직접 만든다 (파랑, 초록, 빨강, 투명도 순서)
buf = bytearray([255, 0, 0, 255, # 점 1: 파란색
                 0, 255, 0, 255])# 점 2: 초록색
# 4. buf의 "위치"를 C++이 알아듣는 모양으로 감싼다 (복사하지 않음)
arr = (ctypes.c_ubyte * len(buf)).from_buffer(buf)
print("메모리 주소를 나타내는 실제 값"+":"+hex(ctypes.addressof(arr)))

# 5. 위치와 개수를 넘겨서 흑백 함수 호출
lib.cope_grayscale_bgra(arr, len(buf))

print(list(buf))   # buf의 숫자가 바뀌어 있으면 C++이 Python의 목록을 직접 고친 것