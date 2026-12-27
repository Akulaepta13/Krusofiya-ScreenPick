import time,json,sys,subprocess,socket,urllib.request,statistics
from pathlib import Path
from concurrent.futures import ThreadPoolExecutor
from sacrebleu.metrics import CHRF

def main():
    model=Path(sys.argv[2]).resolve()
    source,reference=zip(*(x.split("\t") for x in (Path(__file__).parent/"TranslationPairs.tsv").read_text(encoding="utf8").splitlines()))
    with socket.socket() as sock:
        sock.bind(("127.0.0.1",0))
        port=sock.getsockname()[1]
    base=f"http://127.0.0.1:{port}"
    local=urllib.request.build_opener(urllib.request.ProxyHandler({}))
    start=time.perf_counter()
    with open("gemma-bench.log","w") as log:
        process=subprocess.Popen([sys.argv[1],"--host","127.0.0.1","--port",str(port),"-m",str(model),"-ngl","99","-fa","on","-c","4096","-np","8","--no-webui"],stdout=log,stderr=log,creationflags=subprocess.CREATE_NO_WINDOW)
        try:
            for _ in range(400):
                if process.poll() is not None: raise RuntimeError("llama-server stopped")
                try:
                    with local.open(base+"/health",timeout=1) as f:
                        if f.status==200:break
                except OSError:time.sleep(.2)
            else:raise TimeoutError()
            load=time.perf_counter()-start
            print("load",round(load,3),flush=True)
            with ThreadPoolExecutor(max_workers=8) as pool:
                for src,dst,a,b,ac,bc in [(source,reference,"English","Russian","en","ru"),(reference,source,"Russian","English","ru","en")]:
                    def translate(text):
                        prompt=f"<start_of_turn>user\nYou are a professional {a} ({ac}) to {b} ({bc}) translator. Your goal is to accurately convey the meaning and nuances of the original {a} text while adhering to {b} grammar, vocabulary, and cultural sensitivities.\nProduce only the {b} translation, without any additional explanations or commentary. Please translate the following {a} text into {b}:\n\n\n{text}<end_of_turn>\n<start_of_turn>model\n"
                        req=urllib.request.Request(base+"/completion",data=json.dumps(dict(prompt=prompt,n_predict=110,temperature=0,cache_prompt=False,stop=["<end_of_turn>"])).encode(),headers={"Content-Type":"application/json"})
                        with local.open(req,timeout=45) as f:return json.load(f)["content"].strip()
                    def measure(lines):
                        clock=time.perf_counter()
                        out=list(pool.map(translate,lines))
                        return round((time.perf_counter()-clock)*1000),out
                    first=measure([src[16]])
                    print(ac,"first",first,flush=True)
                    single=[measure([line])[0] for line in src[16:24]]
                    full=[measure(src[:40]) for _ in range(3)]
                    out=full[-1][1]+measure(src[40:])[1]
                    chrf=CHRF(word_order=2)
                    score=lambda i,j:round(chrf.corpus_score(out[i:j],[dst[i:j]]).score,1)
                    summary=dict(name=f"gemma-{ac}-{bc}",load_ms=round(load*1000),first=first[0],single=statistics.median(single),full=[v[0] for v in full],score=score(0,44),ui=score(0,16),prose=score(16,32),tech=score(32,40),long=score(40,44))
                    print(summary,flush=True)
                    Path(f"gemma-{ac}-{bc}.json").write_text(json.dumps(dict(summary=summary,outputs=out),ensure_ascii=False,indent=2),encoding="utf8")
        finally:
            if process.poll() is None:process.terminate()
            process.wait(timeout=15)
if __name__=="__main__":main()
