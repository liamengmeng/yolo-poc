# -*- coding: utf-8 -*-
"""CPU 训练 yolov8n。数据量极小，目的是验证流程 + 看基础效果。"""
from ultralytics import YOLO

DATA = r"d:\Users\PC\STM32CubeIDE\workspace_2.2.0\yolo_poc\tiled\data.yaml"
PROJECT = r"d:\Users\PC\STM32CubeIDE\workspace_2.2.0\yolo_poc\runs"

model = YOLO("yolov8n.pt")
model.train(
    data=DATA,
    epochs=60,
    imgsz=640,
    batch=8,
    device="cpu",
    workers=4,
    amp=False,
    patience=20,
    seed=42,
    plots=True,
    project=PROJECT,
    name="poc",
    exist_ok=True,
)
model.val(project=PROJECT, name="poc_val", device="cpu")
