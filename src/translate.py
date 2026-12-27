"""ScreenPick's private stdin/stdout worker. Never log screen text."""
import base64
import os
import re
import sys
import ctranslate2
import pycld2
import sentencepiece


class Model:
    def __init__(self, target):
        folder = {"ru": "big-en-ru", "en": "big-ru-en"}[target]
        self.language = "en" if target == "ru" else "ru"
        self.prefix = [">>rus<<"] if target == "ru" else []
        self.source = sentencepiece.SentencePieceProcessor(model_file=folder + "/source.spm")
        self.target = sentencepiece.SentencePieceProcessor(model_file=folder + "/target.spm")
        self.engine = ctranslate2.Translator(folder, device="cpu", compute_type="int8", intra_threads=4)

    def segments(self, text):
        pieces = self.source.encode(text, out_type=str)
        if len(pieces) <= 160:
            return [self.prefix + pieces + ["</s>"]]
        # Prefer complete sentences. Never translate a truncated prefix as a whole block.
        mid = len(text) // 2
        for pattern in (r"(?<=[.!?])\s+", r"\s+"):
            cuts = [m.end() for m in re.finditer(pattern, text) if mid // 2 < m.end() < mid * 1.5]
            if cuts:
                cut = min(cuts, key=lambda p: abs(p - mid))
                return self.segments(text[:cut]) + self.segments(text[cut:])
        return [None]

    def supported(self, text):
        # Short labels often have no reliable language. Keep the script-based decision for them.
        try:
            reliable, _, languages = pycld2.detect(text, isPlainText=True)
        except pycld2.error:
            return False
        if reliable:
            return languages[0][1] == self.language
        return not any(c.isalpha() and not (c.isascii() or "а" <= c.lower() <= "я" or c in "Ёё") for c in text)

    def translate(self, lines):
        groups = [self.segments(line) if self.supported(line) else [None] for line in lines]
        batch = [part for group in groups for part in group if part]
        answers = self.engine.translate_batch(batch, beam_size=1, max_batch_size=48,
            max_decoding_length=256, max_input_length=0, return_end_token=True) if batch else []
        decoded = []
        for answer in answers:
            tokens = answer.hypotheses[0]
            valid = tokens and tokens[-1] == "</s>" and "<unk>" not in tokens
            decoded.append(self.target.decode(tokens[:-1]).strip() if valid else "")
        stream = iter(decoded)
        for group in groups:
            parts = [next(stream) if piece else "" for piece in group]
            yield " ".join(parts) if all(parts) else ""


def main():
    os.chdir(os.path.dirname(os.path.abspath(__file__)))
    if sys.argv[1:] == ["--check"]:
        for language, sample, alphabet in (("ru", "Open the window.", "[а-яА-Я]"), ("en", "Откройте окно.", "[a-zA-Z]")):
            if not re.search(alphabet, next(Model(language).translate([sample]))):
                raise RuntimeError("Translation pack verification failed")
        return
    current = model = None
    for request in sys.stdin.buffer:
        lang, *fields = request.rstrip(b"\r\n").split(b"\t")
        if lang != current:
            model = None
            model = Model(lang.decode("ascii"))
            current = lang
        lines = [base64.b64decode(x, validate=True).decode("utf-8") for x in fields]
        result = [base64.b64encode(x.encode("utf-8")) for x in model.translate(lines)]
        sys.stdout.buffer.write(b"\t".join(result) + b"\n")
        sys.stdout.buffer.flush()
        del request, fields, lines, result


if __name__ == "__main__":
    main()
