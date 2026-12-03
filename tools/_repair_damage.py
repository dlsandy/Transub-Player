# -*- coding: utf-8 -*-
import re
import xml.etree.ElementTree as ET
from pathlib import Path

ES = Path(r"F:\Transub Player\src\TransubPlayer\Localization\Strings.es.xaml")

REPAIR: dict[str, str] = {
    "Str.Settings.Models.Status.TranslatePartial": "Modelo de traducción: solo runtime — aún falta el modelo seleccionado",
    "Str.Settings.Models.Status.TranslatePartialSized": "Modelo de traducción: solo runtime — aún falta el modelo seleccionado ({0})",
    "Str.Settings.PackStatus.AsrTurboReady": "turbo listo",
    "Str.Settings.PackStatus.AsrReady": "{0} listo",
    "Str.Lan.Status.SeekRestart": "Continuar desde {0}",
    "Str.Update.Center.Subtitle": "Versión de la aplicación",
    "Str.Update.Center.CurrentVersion": "Instalada",
    "Str.Update.Center.ServerVersion": "Más reciente",
    "Str.Update.Center.Changelog.Placeholder": "Las notas aparecen tras comprobar actualizaciones",
    "Str.Update.Center.SourceLabel": "Espejo",
    "Str.Update.Center.Status.Available": "La versión {0} está disponible",
    "Str.Update.Center.Meta.AutoNode": "Las descargas usarán el espejo más rápido según su configuración.",
    "Str.Update.Center.Meta.FixedNode": "Las descargas usarán el espejo {0}.",
    "Str.Update.Center.Meta.PortableHint": "Se conservan la configuración y los modelos en data/.",
    "Str.Update.Center.Meta.InstallerHint": "Es una instalación fija o no puede reemplazarse in situ. Descargue el instalador desde releases.",
    "Str.Update.Center.Meta.ReadyInstall": "Listo para reiniciar e instalar",
    "Str.Update.Center.Meta.Tried": "Se probó {0}",
    "Str.Update.Center.Btn.DownloadInstall": "Descargar e instalar",
    "Str.Update.Center.Hint.PreserveData": "Las actualizaciones portátiles conservan configuración y modelos en data/. Las instalaciones fijas deben usar el instalador de la versión.",
    "Str.Update.AvailableApply": "La versión {1} está disponible (actual {0}, vía {2}).&#x0a;&#x0a;{3}&#x0a;&#x0a;¿Descargar el zip portátil, reemplazar esta carpeta y reiniciar? Se conservan configuración y modelos en data/.",
    "Str.Update.AvailableOpen": "La versión {1} está disponible (actual {0}, vía {2}).&#x0a;&#x0a;{3}&#x0a;&#x0a;Es una instalación fija (o no puede reemplazarse in situ). ¿Abrir la página de releases para descargar el instalador?",
    "Str.Wizard.Install.Intro": "Descarga mpv, whisper turbo y (con traducción activada) llama-server más TranslateGemma 4B en ese orden. Continúe solo cuando todo lo necesario esté listo.",
    "Str.Wizard.Install.DownloadAndNext": "Descargar y continuar",
    "Str.Wizard.Install.Downloading": "Descargando e instalando…",
    "Str.Wizard.Install.MpvMissing": "Reproducción (mpv): falta",
    "Str.Wizard.Install.Step.Mt": "Instalando traducción…",
    "Str.Wizard.Mpv.Ready": "El componente de reproducción mpv está listo.",
    "Str.Wizard.Mpv.Offer": "No se encontró el componente de reproducción mpv. ¿Descargarlo ahora?",
    "Str.Wizard.OpenSite": "Abrir sitio de Transub",
    "Str.Wizard.Engine.AsrMissing": "Modelo de voz no descargado · use el botón inferior o Configuración → Modelos",
    "Str.Settings.Advanced.ModelsTabHint": "Descargar o eliminar modelos ASR/traducción en Modelos.",
    "Str.Main.RestartFromPlayhead.Confirm.Message": (
        "Los subtítulos anteriores a {0} se conservan; el reconocimiento reinicia desde la posición actual.\n\n"
        "¿Continuar?"
    ),
    "Str.Main.Status.AsrFromPlayhead": "Continuando la extracción del original desde {0}",
    "Str.Main.Status.QualityHandoff": "Los subtítulos son para ver al momento · use Transub para producción",
    "Str.Main.Status.SeekGeneratingEta": "Alrededor de {0} s para esta posición · listo hasta {1}",
    "Str.Main.Osd.SeekGeneratingEta": "Alrededor de {0} s hasta que esta posición esté lista",
    "Str.Main.Deps.DialogHint": "Instale primero el reconocimiento para obtener subtítulos; añada la traducción después para el texto traducido.",
    "Str.Main.SourceLang.Confirm.Message": (
        "Al cambiar el idioma del original a 「{0}」 se borran los subtítulos actuales y se vuelve a reconocer desde el inicio.\n\n"
        "¿Continuar?"
    ),
    "Str.Main.SourceLang.Confirm.Message.WithPlayhead": (
        "Al cambiar el idioma del original a 「{0}」 hace falta volver a reconocer.\n"
        "· Sí = desde el inicio (borra todo)\n"
        "· No = desde la posición de reproducción"
    ),
    "Str.Main.Osd.WaitFirstZhOffer": "Los subtítulos van detrás del video. ¿Esperar alrededor de 1 minuto de traducción antes de la reproducción automática la próxima vez?",
    "Str.Settings.Playback.Hint": "Reproducción al abrir, controles en pantalla completa, pasos de búsqueda y escalado de video.",
    "Str.Settings.PrefetchPlaylist.Hint": "Cuando la lista tiene varios archivos, la precarga corre tras el elemento actual; abrir el siguiente puede reutilizar subtítulos precargados.",
    "Str.Settings.VideoEnhance.Tip": "Nitidez en tiempo real, deband y escalado de alta calidad. Desactivado por defecto; también desde el menú del reproductor o durante la reproducción.",
    "Str.Settings.Advanced.UpdateHint": "También puede abrir Ayuda → Buscar actualizaciones. Las compilaciones se publican en GitHub / GitCode Releases. Los paquetes portátiles permiten actualizar sin reinstalar.",
    "Str.Main.Osd.TranslateTargetSourceOnly": "Idioma de traducción cambiado · no hace falta traducir este original",
    "Str.Main.Osd.TranslateModelSourceOnly": "Modelo de traducción cambiado · no hace falta traducir este original",
    "Str.Main.Menu.VideoEnhance.Tip": "Nitidez en tiempo real, deband y escalado de alta calidad — visible incluso a 1:1. Desactivado por defecto. Pulse V para alternar.",
}


def main() -> None:
    raw = ES.read_text(encoding="utf-8")
    pat = re.compile(
        r'(<sys:String x:Key="(Str\.[^"]+)"[^>]*>)(.*?)(</sys:String>)',
        re.S,
    )

    def sub(m: re.Match[str]) -> str:
        k = m.group(2)
        if k in REPAIR:
            return f"{m.group(1)}{REPAIR[k]}{m.group(4)}"
        return m.group(0)

    ES.write_text(pat.sub(sub, raw), encoding="utf-8")
    ET.parse(ES)
    print("repaired", len(REPAIR))


if __name__ == "__main__":
    main()