# Showcase Image Finisher

コレクションのカタログ／ショーケース用画像を作るための、Windows 向け
画像仕上げツールです。商品写真に対して **背景除去 → 透明余白の
トリミング → 出力** を、複数ファイルまとめて一括で行います。

```mermaid
flowchart LR
    A[商品写真<br/>PNG / JPEG / WebP など] --> B[背景除去<br/>ONNX モデル]
    B --> C[透明余白を<br/>輪郭までトリミング]
    C --> D[保存<br/>PNG / WebP / JPEG XL / AVIF]
```

## 特徴

- **ドラッグ＆ドロップ対応** ― ウィンドウのどこへでもファイルを
  落とせます。「ファイルを追加」ボタンからも選択可。フォルダを
  落とすと中の画像を読み込みます
- **複数ファイルを一括処理** ― 1件ごとに進み具合と結果を表示し、
  途中で中止もできます
- **出力は「容量優先（非可逆）」が既定、可逆も選択可** ― PNG /
  WebP / JPEG XL / AVIF から選択。容量優先（既定オン）では非可逆で
  大幅に小さくなります（PNG は256色へ量子化、WebP は画質90、
  JPEG XL は distance 1.0、AVIF は画質90）。チェックを外すと
  可逆で出力します
- **背景除去は rembg と同一方式** ― 同じ ONNX モデルを使い、前処理
  （リサイズ → 画像の最大値で正規化 → チャンネルごとの標準化）も
  rembg の実装に合わせてあります（本体の出力と一致することを
  検証済み）。Python のインストールは不要です
- **トリミングは輪郭いっぱい** ― 背景除去で生じる微小なα値のノイズ
  （α ≤ 8）を透明として掃除してから切り取るため、被写体が小さく
  ならない、余白のない仕上がりになります
- **仕上げの選択肢** ― 輪郭のフリンジ除去、一番大きい被写体だけに
  合わせるトリミング、手前の被写体だけ残す（深度推定で、背景の箱に
  印刷されたイラストなど平面の背景側を切り離します）、
  内部の透けを直す二段判定（既定で有効。窓やナンバープレートが背景と
  誤判定されて透ける場合に、外側を関係ない色で塗って判定し直します。
  内部に透明な穴がある画像だけ二段目が動き、その分処理時間が増えます）、
  半透明の内部を締めるアルファガード（既定で有効。白い車体などが
  半透明になってしまう場合に、内部の大きな半透明の塊だけを不透明に
  締めます。本当に透ける部分と小さい半透明はそのままです）、
  余白（px、上／下／左／右を個別に指定）、
  アスペクト比の固定（16:9／4:3／3:2／1:1、被写体を中心に広げ、
  元画像からはみ出す分は透過で補います）、左右反転ができます
- **プレビューと設定の保存** ― 選択したファイルの元画像／処理後を
  その場で確認でき、設定は次回起動時に復元されます
- **テーマは3種** ― ダーク／ライト／標準（初期の既定デザイン）から
  選択できます
- **リストの表示とコピー** ― 状態の長い文は折り返して全文が表示され、
  行の情報は Ctrl+C または右クリックメニューでコピーできます。
  リストの文字サイズも変更できます

## 使い方

1. 画像ファイルをウィンドウへドロップするか、「ファイルを追加」
   ボタンからファイルを追加します（複数選択可）
2. 背景除去モデル、出力形式、出力先、ファイル名の接尾辞
   （初期値 `_finished`）を設定します
3. 「実行」を押します

出力先は「入力と同じフォルダ」か「指定フォルダ」から選べます。
同名ファイルがある場合はスキップします（「同名ファイルを上書き」
をチェックすると上書きします）。

## 対応形式

| 入力 | PNG / JPEG / WebP / BMP / GIF / TIFF / ICO（デコードは SkiaSharp に依存します）。AVIF は avifdec.exe を exe と同じフォルダに置くと入力できます。HEIC / JPEG XL は入力に対応していません。読めないファイルは、そのファイルだけ、中身の形式名を添えてエラーとして表示されます |
|---|---|
| 出力 | PNG、WebP、JPEG XL（要 jxl.dll）、AVIF（要 avifenc.exe）。既定は「容量優先（非可逆）」、チェックを外すと可逆 |

## 背景除去モデル

初回実行時に、選択したモデルを
`%LOCALAPPDATA%\ShowcaseImageFinisher\models` へ自動ダウンロード
します（配布元の MD5 で検証します）。

| モデル | 特徴 |
|---|---|
| isnet-general-use | 高品質・重め（入力 1024×1024） |
| BiRefNet-lite | 最高品質・重い（入力 1024×1024、約224MB）。マスクの薄い残りが最も少ない一方、1枚あたり十数秒以上かかることがあり、メモリも多く使います。選択するとモデル欄の横に注意が表示されます |
| u2net | 標準（入力 320×320） |
| u2netp | 高速・軽量（入力 320×320） |

モデルは [rembg](https://github.com/danielgatis/rembg) の公式配布
（ONNX 形式）をそのまま利用しています。

「手前の被写体だけ残す」を使う場合は、深度推定モデル
Depth Anything V2 Small（ONNX 形式、約99MB、Apache-2.0）も
初回のみ同じ場所へ自動ダウンロードします。
効き具合は「深度の許容幅」スライダー（0.00〜0.30、既定 0.14）で
調整できます。小さいほど奥の印刷を強く切りますが、被写体の遠い
部分まで削る危険があります。

## PNG の容量優先を高品質にする場合（任意）

「容量優先」オン時の PNG 量子化は、内蔵の量子化でも処理できますが、
libimagequant の DLL を置くと、より高品質な量子化になります
（パレット上限は実測に基づき192色で使います）。

- MSYS2 のパッケージ `mingw-w64-x86_64-libimagequant` などから
  x64 版 `libimagequant.dll` を取り出し、exe と同じフォルダに
  置いてください。依存は Windows 標準 DLL のみです
  入手先：[MSYS2 のパッケージページ](https://packages.msys2.org/packages/mingw-w64-x86_64-libimagequant)
- 置いてあるかどうかは、出力形式で PNG を選んだときに形式の横に
  表示される注記で確認できます
- libimagequant は GPLv3（または商用ライセンス）のライブラリです。
  ソースは https://github.com/ImageOptim/libimagequant で入手できます

## JPEG XL を使う場合

libjxl 公式リリース（0.11 以降）の **x64 版**パッケージ
`jxl-x64-windows.zip` から、次の DLL をすべて取り出し、この
アプリの exe と同じフォルダに置いてください。

- `jxl.dll`、`jxl_threads.dll`、`jxl_cms.dll`
- `brotlicommon.dll`、`brotlidec.dll`、`brotlienc.dll`

32bit（x86）版や ARM64 版など、ビット数の違う DLL は読み込め
ません。出力形式で JPEG XL を選んだときに形式の横に表示される
注記に、置いた DLL のビット数や不足している依存 DLL が表示
されます。依存 DLL をすべて置いても
読み込めない場合は、Microsoft Visual C++ 再頒布可能
ランタイム（x64）のインストールが必要です
（https://aka.ms/vs/17/release/vc_redist.x64.exe ）。
DLL が無い場合は JPEG XL だけがエラーになり、PNG / WebP は
そのまま使えます。

- libjxl: https://github.com/libjxl/libjxl/releases

## AVIF を使う場合

libavif 公式リリースの **Windows 版**パッケージ
`windows-artifacts.zip` から `avifenc.exe` を取り出し、この
アプリの exe と同じフォルダに置いてください（単体で動作し、
依存 DLL はありません）。
置いてあるかどうかは、出力形式で AVIF を選んだときに形式の横に
表示される注記で確認できます。
avifenc.exe が無い場合は AVIF だけがエラーになり、他の形式は
そのまま使えます。

AVIF ファイルを入力に使う場合は、同じパッケージから
`avifdec.exe` も取り出して同じフォルダに置いてください。
ブラウザが `.jpg` の名前で保存した AVIF（Amazon 等の商品画像に
あります）も、そのまま読み込めます。

- libavif: https://github.com/AOMediaCodec/libavif/releases

## ビルドと実行

- Visual Studio 2022 と .NET 8 SDK で `ShowcaseImageFinisher.sln`
  を開いてビルドします
- 実行には .NET 8 Desktop Runtime が必要です
  （フレームワーク依存の構成です）

## 使用ライブラリ

- [ONNX Runtime](https://onnxruntime.ai/) ― 背景除去モデルの実行
- [SkiaSharp](https://github.com/mono/SkiaSharp) ― 画像の入出力と加工
- [libjxl](https://github.com/libjxl/libjxl) ― JPEG XL 出力（任意、DLL を別途配置）
- [libimagequant](https://github.com/ImageOptim/libimagequant) ― PNG の量子化（任意、DLL を別途配置）
- [libavif](https://github.com/AOMediaCodec/libavif) ― AVIF 出力（任意、avifenc.exe を別途配置）

---

## Summary (English)

A Windows (WPF) batch tool that finishes product photos for collection
catalogs and showcases: background removal with the same ONNX models
and preprocessing as rembg (verified to match rembg's output), tight
trimming of transparent margins (cleaning near-zero alpha noise first),
and export to PNG, WebP, JPEG XL (via libjxl, DLL not bundled), or
AVIF (via the official avifenc.exe, not bundled). Lossy "size
priority" output is the default; lossless is one checkbox away.
Drop files anywhere on the window or use the add button.
