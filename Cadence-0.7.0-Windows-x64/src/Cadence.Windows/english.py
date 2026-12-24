"""One offline translation job. Read JSON on stdin, stream batches by original line index."""
import json
import os
from pathlib import Path
import re
import sys

os.environ["OPENBLAS_NUM_THREADS"] = "1"
os.environ["OMP_NUM_THREADS"] = "2"

# Languages shared by the local identifier and the NLLB model.
TAGS = dict(item.split(":") for item in """
af:afr_Latn am:amh_Ethi ar:arb_Arab as:asm_Beng az:azj_Latn be:bel_Cyrl bg:bul_Cyrl
bn:ben_Beng bs:bos_Latn ca:cat_Latn cs:ces_Latn cy:cym_Latn da:dan_Latn de:deu_Latn
el:ell_Grek en:eng_Latn eo:epo_Latn es:spa_Latn et:est_Latn eu:eus_Latn fa:pes_Arab
fi:fin_Latn fr:fra_Latn ga:gle_Latn gl:glg_Latn gu:guj_Gujr he:heb_Hebr hi:hin_Deva
hr:hrv_Latn hu:hun_Latn hy:hye_Armn id:ind_Latn is:isl_Latn it:ita_Latn ja:jpn_Jpan
ka:kat_Geor kk:kaz_Cyrl km:khm_Khmr kn:kan_Knda ko:kor_Hang la:lat_Latn lo:lao_Laoo
lt:lit_Latn lv:lvs_Latn mk:mkd_Cyrl ml:mal_Mlym mn:khk_Cyrl mr:mar_Deva ms:zsm_Latn
mt:mlt_Latn ne:npi_Deva nl:nld_Latn no:nob_Latn or:ory_Orya pa:pan_Guru pl:pol_Latn
ps:pbt_Arab pt:por_Latn ro:ron_Latn ru:rus_Cyrl si:sin_Sinh sk:slk_Latn sl:slv_Latn
sq:als_Latn sr:srp_Cyrl sv:swe_Latn sw:swh_Latn ta:tam_Taml te:tel_Telu th:tha_Thai
tl:tgl_Latn tr:tur_Latn uk:ukr_Cyrl ur:urd_Arab uz:uzn_Latn vi:vie_Latn zh:zho_Hans
""".split())


def language(sample):
    if re.search(r"[\u3041-\u3096\u30a1-\u30fa]", sample):
        return "ja"
    if re.search(r"[\uac00-\ud7af]", sample):
        return "ko"
    if re.search(r"[\u4e00-\u9fff]", sample):
        return "zh"
    import py3langid
    return py3langid.classify(sample[:8000])[0]


def translate(rows):
    source = language("\n".join(rows.values()))
    if source not in TAGS or source == "en":
        print(json.dumps({"status": "english" if source == "en" else "unsupported"}), flush=True)
        return

    import ctranslate2
    import sentencepiece
    path = Path(__file__).resolve().parent.parent / "Translator" / "model"
    tokenizer = sentencepiece.SentencePieceProcessor(model_file=str(path / "sentencepiece.bpe.model"))
    model = ctranslate2.Translator(str(path), device="cpu", compute_type="int8",
                                  inter_threads=1, intra_threads=3)
    inputs = []
    for index, original in rows.items():
        text = original.strip()
        # English interjections in a song written in a different script.
        if not TAGS[source].endswith("_Latn") and text.isascii():
            continue
        pieces = tokenizer.encode(text, out_type=str)
        if not pieces or len(pieces) > 384:
            continue
        inputs.append((index, [TAGS[source], *pieces, "</s>"]))

    while inputs:
        batch, inputs = inputs[:5], inputs[5:]
        results = model.translate_batch(
            [tokens for _, tokens in batch], target_prefix=[["eng_Latn"]] * len(batch),
            beam_size=3, max_decoding_length=128, no_repeat_ngram_size=3)
        lines = {}
        for (index, _), result in zip(batch, results):
            text = tokenizer.decode(result.hypotheses[0][1:]).strip()
            if text and text.casefold() != rows[index].strip().casefold():
                lines[index] = text
        print(json.dumps({"lines": lines}), flush=True)
    print(json.dumps({"status": "ready"}), flush=True)


if __name__ == "__main__":
    translate(json.load(sys.stdin))
