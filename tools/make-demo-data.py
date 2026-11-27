# 生成演示用的假便签库 + 假状态（不含任何真实数据）
import json, os, sqlite3, sys

root = sys.argv[1]
ls = os.path.join(root, "Packages", "Microsoft.MicrosoftStickyNotes_8wekyb3d8bbwe", "LocalState")
os.makedirs(ls, exist_ok=True)
os.makedirs(os.path.join(root, "StickyCheck"), exist_ok=True)

db = os.path.join(ls, "plum.sqlite")
if os.path.exists(db):
    os.remove(db)

con = sqlite3.connect(db)
con.execute("""CREATE TABLE "Note" ("Text" varchar, "WindowPosition" varchar, "IsOpen" integer,
  "IsAlwaysOnTop" integer, "Theme" varchar, "Id" varchar primary key not null, "ParentId" varchar,
  "CreatedAt" bigint, "DeletedAt" bigint, "UpdatedAt" bigint)""")

def note(nid, theme, body, updated):
    con.execute("INSERT INTO Note (Text, Theme, Id, DeletedAt, UpdatedAt) VALUES (?,?,?,0,?)",
                (body, theme, nid, updated))

A = "11111111-1111-1111-1111-111111111111"
B = "22222222-2222-2222-2222-222222222222"
C = "33333333-3333-3333-3333-333333333333"
D = "44444444-4444-4444-4444-444444444444"

note(A, "Yellow", (
    "\\id=a1000000-0000-0000-0000-000000000001\\b 本周工作\\b0 \n"
    "\\id=a1000000-0000-0000-0000-000000000002 1、整理项目文档\n"
    "\\id=a1000000-0000-0000-0000-000000000003 2、回复客户邮件\n"
    "\\id=a1000000-0000-0000-0000-000000000004 3、准备周会材料\n"
    "\\id=a1000000-0000-0000-0000-000000000005 4、提交报销单\n"
), 639000000000000000)

note(B, "Green", (
    "\\id=b2000000-0000-0000-0000-000000000001\\b 学习计划\\b0 \n"
    "\\id=b2000000-0000-0000-0000-000000000002 1、读完《WPF 实战》数据绑定一章\n"
    "\\id=b2000000-0000-0000-0000-000000000003 2、写一个拖放排序的小 demo\n"
    "\\id=b2000000-0000-0000-0000-000000000004 3、把笔记整理成一篇博客\n"
), 638999000000000000)

note(C, "Pink", (
    "\\id=c3000000-0000-0000-0000-000000000001\\b 生活采购\\b0 \n"
    "\\id=c3000000-0000-0000-0000-000000000002 - 牛奶\n"
    "\\id=c3000000-0000-0000-0000-000000000003 - 面包\n"
    "\\id=c3000000-0000-0000-0000-000000000004 - 咖啡豆\n"
    "\\id=c3000000-0000-0000-0000-000000000005 - 洗洁精\n"
), 638998000000000000)

note(D, "Blue", (
    "\\id=d4000000-0000-0000-0000-000000000001\\b 阳台改造\\b0 \n"
    "\\id=d4000000-0000-0000-0000-000000000002 1、量尺寸\n"
    "\\id=d4000000-0000-0000-0000-000000000003 2、选地砖\n"
    "\\id=d4000000-0000-0000-0000-000000000004 3、约师傅上门\n"
), 638997000000000000)

con.commit()
con.close()

state = {
    "Done": {
        A + "|3、准备周会材料": 1795500000,
        B + "|1、读完《WPF 实战》数据绑定一章": 1795400000,
    },
    "HasPosition": False,
    "Left": 0.0,
    "Top": 0.0,
    "Pinned": True,
    "Order": [A, B, C, D],
    "PinnedNotes": [A],
    "NoteCategory": {A: "cat-work", B: "cat-study", C: "cat-life"},
    "Categories": [
        {"Id": "cat-work", "Name": "工作"},
        {"Id": "cat-study", "Name": "学习"},
        {"Id": "cat-life", "Name": "生活"},
    ],
    "SelectedCategory": "",
    "View": "todo",
    "FollowSticky": False,
    "StartAtLogon": False,
}
with open(os.path.join(root, "StickyCheck", "state.json"), "w", encoding="utf-8") as f:
    json.dump(state, f, ensure_ascii=False, indent=2)

print("fake localappdata ready at", root)
