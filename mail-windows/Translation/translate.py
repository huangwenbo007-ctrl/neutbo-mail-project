import sys
import textwrap
from pathlib import Path

import ctranslate2
import sentencepiece

root = Path(__file__).resolve().parent
model = root / "en-zh"
processor = sentencepiece.SentencePieceProcessor(model_file=str(model / "sentencepiece.model"))
translator = ctranslate2.Translator(str(model / "model"), device="cpu", compute_type="int8", intra_threads=2)
text = sys.stdin.buffer.read().decode("utf-8")
lines = text.splitlines()
segments = [textwrap.wrap(line, width=800) for line in lines]
inputs = [processor.encode(part, out_type=str) for line in segments for part in line]
translated = iter(translator.translate_batch(inputs, max_batch_size=8, beam_size=4))
output = [
    " ".join(processor.decode(next(translated).hypotheses[0]).replace("\u2581", " ").strip() for _ in line)
    for line in segments
]
sys.stdout.buffer.write("\n".join(output).encode("utf-8"))
