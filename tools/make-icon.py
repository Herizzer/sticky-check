# 生成 app.ico：便签纸 + 对勾 + 划线
import os
from PIL import Image, ImageDraw

OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "app.ico")
S = 256
img = Image.new("RGBA", (S, S), (0, 0, 0, 0))
d = ImageDraw.Draw(img, "RGBA")

# 纸：圆角矩形 + 右上角折角
paper = (255, 246, 176, 255)
d.rounded_rectangle([16, 16, 240, 240], radius=34, fill=paper, outline=(220, 190, 90, 255), width=5)

# 折角
fold = (24, 24, 96, 96)
d.polygon([(240, 24), (240, 96), (168, 24)], fill=(255, 238, 150, 255), outline=(220, 190, 90, 255))

# 文本行
line_col = (168, 132, 40, 255)
for y, x2 in ((96, 208), (134, 208), (172, 208)):
    d.rounded_rectangle([44, y, x2, y + 13], radius=6, fill=line_col)

# 对勾（墨绿）
check = [(92, 172), (126, 208), (196, 116)]
d.line(check, fill=(28, 140, 100, 255), width=22, joint="curve")
for p in check:
    d.ellipse([p[0] - 11, p[1] - 11, p[0] + 11, p[1] + 11], fill=(28, 140, 100, 255))

img.save(OUT, format="ICO", sizes=[(16, 16), (24, 24), (32, 32), (48, 48), (64, 64), (128, 128), (256, 256)])
print("wrote", os.path.abspath(OUT))
