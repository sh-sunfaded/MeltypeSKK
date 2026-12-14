# Zenzai NPU (FastFlowLM) 移行 spike 結果報告

- ブランチ: feature/zenzai-npu-fastflowlm (from feature/skk-marker-hybrid @ 11fa5e1c)
- 日付: 2026-12-14
- 結論: **NPU (FastFlowLM) への移行は見送り。現状の CPU llama-server (-ngl 0 -t 4) を維持する**

## 目的

Zenzai (zenz-v3.2-small-Q5_K_M) の推論を llama-server (CPU) から FastFlowLM (XDNA2 NPU) へ
移すと、速度・省電力の面で得かを実測で判断する。明確に有利なデータが出た場合のみ完全シフトする方針だった。

## 環境 (devhost)

- HP OmniBook 5 / Ryzen AI 7 350 (Krackan Point): Zen5 CPU, Radeon 860M iGPU, XDNA2 NPU (50 TOPS INT8)
- NixOS 26.11 / kernel 7.3.4 / amdxdna 0.10 / NPU FW 1.1.2.64 / aie2p, /dev/accel/accel0
- FastFlowLM (flm) v1.0.10, モデル: gemma3:1b (Gemma3-1B-NPU2, Q4NX)
- llama-server (Meltype同梱 zenzai バンドル): zenz-v3.2-small-Q5_K_M.gguf, -ngl 0 -t 4, port 38875

## 計測 (同一プロンプト, max_tokens=64)

| 条件 | 所要時間 | 実効速度 |
|---|---|---|
| llama-server CPU + zenz-v3.2-small-Q5_K_M | 0.08〜0.16 s (3回) | 約 400〜800 tok/s |
| flm NPU + gemma3:1b | 1.26 s | 約 50 tok/s |

※ モデルが異なるため厳密な同条件比較ではないが、zenz-v3.2-small は小型モデルであり、
NPU 側が10倍以上遅い結果から「NPUの方が速い」は成立しない。

## NPU 移行の制約 (調査で判明)

- FastFlowLM のカスタムモデル変換は GGUF Q4_0/Q4_1 → Q4NX のみ対応。
  zenz-v3.2-small-Q5_K_M はそのまま載せられず、再量子化 (品質低下) が必要。
- llama.cpp は XDNA NPU 非対応のため、flm 以外の選択肢もない。
- NPU は短時間・断続の変換用途では省電力メリットが CPU の速度優位を上回らない。

## 次の一手

- Zenzai は現行どおり CPU llama-server で運用する。
- 速度改善が必要になった場合は「Vulkan ビルド llama-server + -ngl 開放 (iGPU)」を別途検討する。
- このブランチは記録用に残す。マージせず close。
