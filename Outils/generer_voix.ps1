# Génère les voix du jeu (fichiers WAV) avec la synthèse vocale de Windows.
# Les fichiers sont écrits dans Assets/Resources/Voix/ : Unity les charge automatiquement
# (GameVoice.cs). Le NOM du fichier sert d'identifiant dans le code : ne pas le changer.
#
# Utilisation (PowerShell, depuis le dossier du projet) :
#   powershell -ExecutionPolicy Bypass -File Outils\generer_voix.ps1
#   powershell -ExecutionPolicy Bypass -File Outils\generer_voix.ps1 -Voix Julie
# Voix françaises disponibles sur ce PC : Paul (homme), Julie (femme), Hortense (femme).
# Pour changer une phrase : modifier le texte ci-dessous puis relancer le script.

param(
    [string]$Voix = "Paul",
    [double]$Vitesse = 1.1   # 1.0 = normal
)

$phrases = [ordered]@{
    "debut"          = "C'est parti ! L'IA se met en route vers l'ISIB."
    "tour_ia"        = "Au tour de l'IA."
    "temps_ecoule"   = "Temps écoulé ! Au tour de l'IA."
    "tour_joueur"    = "À toi de jouer ! Place Godzilla."
    "reste_5"        = "Attention, il te reste cinq secondes !"
    "4"              = "Quatre."
    "3"              = "Trois."
    "2"              = "Deux."
    "1"              = "Un."
    "trop_pres_ia"   = "Trop près de l'IA ! Tu ne peux pas l'écraser."
    "trop_pres_isib" = "Trop près de l'ISIB ! Tu ne peux pas le bloquer."
    "detour"         = "Bien joué ! L'IA doit faire un détour."
    "ia_coincee"     = "L'IA est coincée ! Termine ton tour pour gagner."
    "ia_proche"      = "Attention ! L'IA est presque arrivée à l'ISIB !"
    "godzilla_perdu" = "Je ne vois plus Godzilla ! Pose-le bien à plat dans une rue."
    "victoire"       = "Victoire ! L'IA est encerclée. Bravo !"
    "defaite"        = "Défaite ! L'IA a atteint l'ISIB."
}

$projet = Split-Path -Parent $PSScriptRoot
$sortie = Join-Path $projet "Assets\Resources\Voix"
New-Item -ItemType Directory -Force $sortie | Out-Null

Add-Type -AssemblyName System.Runtime.WindowsRuntime
$null = [Windows.Media.SpeechSynthesis.SpeechSynthesizer,Windows.Media.SpeechSynthesis,ContentType=WindowsRuntime]
$null = [Windows.Storage.Streams.DataReader,Windows.Storage.Streams,ContentType=WindowsRuntime]
$asTask = ([System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object {
    $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1' })[0]
function Await($op, [Type]$t) { $task = $asTask.MakeGenericMethod($t).Invoke($null, @($op)); $task.Wait(); $task.Result }

$synth = New-Object Windows.Media.SpeechSynthesis.SpeechSynthesizer
$v = [Windows.Media.SpeechSynthesis.SpeechSynthesizer]::AllVoices | Where-Object { $_.DisplayName -like "*$Voix*" -and $_.Language -like "fr*" } | Select-Object -First 1
if ($null -eq $v) { Write-Error "Voix '$Voix' introuvable."; exit 1 }
$synth.Voice = $v
$synth.Options.SpeakingRate = $Vitesse

foreach ($id in $phrases.Keys) {
    $stream = Await ($synth.SynthesizeTextToStreamAsync($phrases[$id])) ([Windows.Media.SpeechSynthesis.SpeechSynthesisStream])
    $reader = New-Object Windows.Storage.Streams.DataReader($stream.GetInputStreamAt(0))
    $n = [uint32]$stream.Size
    $null = Await ($reader.LoadAsync($n)) ([uint32])
    $bytes = New-Object byte[] $n
    $reader.ReadBytes($bytes)
    [IO.File]::WriteAllBytes((Join-Path $sortie "$id.wav"), $bytes)
    Write-Output ("{0,-15} {1}" -f $id, $phrases[$id])
}
Write-Output "Voix '$($v.DisplayName)' : $($phrases.Count) fichiers dans $sortie"
