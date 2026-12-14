# -*- coding: utf-8 -*-
"""命令行切片入口：实际逻辑在 tiling.py，本文件只保留路径配置和打印。"""
import os

import tiling as T

# 路径相对脚本自身位置解析：工作区目录改名/搬迁后不用改代码
HERE = os.path.dirname(os.path.abspath(__file__))
WS = os.path.dirname(HERE)
SRC_IMG = os.path.join(WS, "dataset", "images")
SRC_LBL = os.path.join(WS, "dataset", "labels")
OUT = os.path.join(HERE, "tiled")
NAMES = ["defect0", "defect1"]   # 名称待工程师确认

# 按原图划分 train/val，避免同图切块泄漏；val 需含两个类别
VAL_IMAGES = [
    "Image_20261207135458253",   # 含 class1
    "Image_20261207134816653",   # 含 class0 大框
    "Image_20261207135148519",   # 含 class0 两个框
]


def main():
    stats = T.tile_dataset(SRC_IMG, SRC_LBL, OUT, NAMES, val_images=VAL_IMAGES)
    for row in stats["per_image"]:
        print(f"{row['image']} [{row['split']}] boxes={row['boxes']} "
              f"pos_tiles={row['pos']} neg_tiles={row['neg']}")
    print("TOTAL", {k: v for k, v in stats.items() if k != "per_image"})


if __name__ == "__main__":
    main()
