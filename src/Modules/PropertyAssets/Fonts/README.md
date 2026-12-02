# Parking OCR reference fonts

Unmodified DejaVu Sans regular and bold from the installed Ubuntu `fonts-dejavu-core` font distribution. Upstream: https://dejavu-fonts.github.io/; license: https://dejavu-fonts.github.io/License.html. The font copyright and redistribution permission are preserved in `DejaVu-LICENSE.txt`, embedded in the assembly and copied to publish output. Debian packaging-only license sections do not apply to these font binaries.

SHA-256:

```text
ae7b7855e115a5966d8b1b3f80f254ccc117ec86f9965e202ee2940453837280  DejaVuSans.ttf
5c1247acef7f2b8522a31742c76d6adcb5569bacc0be7ceaa4dc39dd252ce895  DejaVuSans-Bold.ttf
```

Parking OCR loads these embedded fonts directly through Skia rather than requiring an OS font manager. Additional installed fonts remain optional matching templates. This does not install fonts on the host or change Skia/.NET package versions.
