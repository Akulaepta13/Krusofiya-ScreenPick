import time, sys, statistics, json
start=time.perf_counter()
import ctranslate2 as ct
import sentencepiece as sp
from pathlib import Path

def translator(folder, beam, threads):
    argos=folder.name.startswith("argos")
    m2m=folder.name.startswith("m2m")
    if m2m:
        language=folder.name.split("-")[-1]
        folder=Path("m2m")
    def tokenizer(name):
        if m2m:return sp.SentencePieceProcessor(model_file=str(folder/"sentencepiece.bpe.model"))
        return sp.SentencePieceProcessor(model_file=str(folder/("sentencepiece.model" if argos else name+".spm")))
    src,dst=tokenizer("source"),tokenizer("target")
    prefix=[">>rus<<"] if folder.name=="big-en-ru" else []
    if m2m:prefix=["__en__" if language=="ru" else "__ru__"]
    suffix=[] if argos else ["</s>"]
    model=ct.Translator(str(folder),device="cpu",compute_type="int8",intra_threads=threads)
    def run(lines):
        tokens=[prefix+src.encode(x,out_type=str)+suffix for x in lines]
        target=[["__"+language+"__"] for _ in lines] if m2m else None
        out=model.translate_batch(tokens,beam_size=beam,max_batch_size=32,max_decoding_length=110,target_prefix=target)
        return [dst.decode(x.hypotheses[0][int(m2m):]) for x in out]
    return run

def main():
    name,beam,threads=sys.argv[1:4]
    folder=Path(name)
    pairs=[row.split('\t') for row in (Path(__file__).parent/"TranslationPairs.tsv").read_text(encoding='utf8').splitlines()]
    src,dst=zip(*pairs)
    if name.endswith("en"):src,dst=dst,src
    infer=translator(folder,int(beam),int(threads))
    infer([src[16]])
    cold=round((time.perf_counter()-start)*1000)
    def timing(lines):
        start=time.perf_counter()
        out=infer(lines)
        return round((time.perf_counter()-start)*1000),out
    single=[timing([line])[0] for line in src[16:24]]
    full=[timing(src[:40]) for _ in range(3)]
    predictions=full[-1][1]+infer(src[40:])
    import psutil
    mem=round(psutil.Process().memory_info().peak_wset/1048576)
    from sacrebleu.metrics import CHRF
    metric=CHRF(word_order=2)
    def score(a,b):
        return round(metric.corpus_score(predictions[a:b],[dst[a:b]]).score,1)
    summary=dict(name=name,beam=int(beam),threads=int(threads),cold=cold,single=statistics.median(single),full=[f[0] for f in full],peak=mem,score=score(0,44),ui=score(0,16),prose=score(16,32),tech=score(32,40),long=score(40,44))
    print(json.dumps(summary),flush=True)
    Path(f"{name}-{beam}-{threads}.json").write_text(json.dumps(dict(summary=summary,outputs=predictions),ensure_ascii=False,indent=2),encoding="utf8")
if __name__=="__main__":main()
