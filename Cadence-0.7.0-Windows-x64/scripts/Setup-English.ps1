param(
    [string]$OutputRoot = (Join-Path (Split-Path -Parent $PSScriptRoot) 'output'),
    [switch]$VerifyOnly
)
# Explicit local provisioning only. Cadence itself never downloads models.
$ErrorActionPreference = 'Stop'
$folder = Join-Path $OutputRoot 'Translator'
$runtime = Join-Path $folder 'runtime'
$model = Join-Path $folder 'model'
$base = 'https://huggingface.co/mydubber-org/nllb-200-distilled-600M-ct2-int8/resolve/9e63a771e9ec358ef812d2ea149d97e16d5f8cee'
$hashes = [ordered]@{
    'LICENSE' = '41003D4A74749C0220E33DD415042164B5A1093ED401F36277234F772D22D3D0'
    'README.md' = '062213FA2BE9FC6361701CBD93959EFF5C8A18E01345B9E756E4CC78F5B760DF'
    'config.json' = '72901FBD8ABD89FB5CF4A388F26FC681F5C4C58A1E1A88B30B879F107270E7EE'
    'shared_vocabulary.json' = '768AA4170693765CB4C62FC485EA4FD954CD3E5A44BC645D11D83F41F2393776'
    'sentencepiece.bpe.model' = '14BB8DFB35C0FFDEA7BC01E56CEA38B9E3D5EFCDCB9C251D6B40538E1AAB555A'
    'model.bin' = '2DD4860E679616FF223F46B7D8262D816996A7F25AEA0ADC39836131B1EF8558'
}
if (!$VerifyOnly) {
    if (Test-Path -LiteralPath $folder) { throw "Translator folder already exists. Use -VerifyOnly to check it." }
    [IO.Directory]::CreateDirectory($model) | Out-Null
}
foreach ($name in $hashes.Keys) {
    $target = Join-Path $model $name
    if (!$VerifyOnly) {
        curl.exe --fail --silent --show-error --location --retry 2 "$base/$name" --output $target
        if ($LASTEXITCODE -ne 0) { throw "Download failed for $name" }
    }
    if ((Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash -ne $hashes[$name]) {
        throw "Unexpected model file $name"
    }
}
if (!$VerifyOnly) {
    $archive = Join-Path $folder 'python-3.14.3-embed-amd64.zip'
    curl.exe --fail --silent --show-error --location 'https://www.python.org/ftp/python/3.14.3/python-3.14.3-embed-amd64.zip' --output $archive
    if ($LASTEXITCODE -ne 0) { throw 'Failed to obtain the embedded runtime.' }
    Expand-Archive -LiteralPath $archive -DestinationPath $runtime
}
$exe = Join-Path $runtime 'python.exe'
$signature = Get-AuthenticodeSignature -LiteralPath $exe
if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notmatch 'Python Software Foundation') {
    throw 'Python signature verification failed.'
}
if (!$VerifyOnly) {
    python -m pip --disable-pip-version-check install --no-cache-dir --no-compile --only-binary=:all: --platform win_amd64 --python-version 3.14 --abi cp314 --implementation cp --target "$runtime\packages" --index-url https://pypi.org/simple 'ctranslate2==4.9.4' 'sentencepiece==0.2.3' 'py3langid==0.4.0' 'numpy==2.5.5' 'pyyaml==6.0.5'
    if ($LASTEXITCODE -ne 0) { throw 'Translation package installation failed.' }
    Add-Content -LiteralPath "$runtime\python314._pth" -Value 'packages' -Encoding Ascii
    Remove-Item -LiteralPath $archive
}
& $exe -I -B -X utf8 -c "import ctranslate2, sentencepiece, py3langid; assert ctranslate2.contains_model(__import__('sys').argv[1]); print('Local English translator verified.')" $model
if ($LASTEXITCODE -ne 0) { throw 'Translator runtime check failed.' }
