# FlexCAN_T4 for the normal RCteensy build

CAN library by Antonio Brewer (tonton81), MIT license (notice in the files).

Copied 2027-01-01 from the AgIsoStack library (AgIsoStack++ `d29e670`) made by `AgIsoStack/make_lib.sh`. It replaces Teensyduino's copy, which doesn't have these two fixes:

- `write()`: a send could clash with the library's transmit interrupt (AgIsoStack++ PR #987).
- `events()`: a waiting frame could be sent several times and the frames behind it dropped (AgIsoStack++ PR #989).

**Our changes**, neither in the CAN code itself:

- The three `.tpp` files are renamed to `_impl.hpp`, because the Arduino builder doesn't copy `.tpp` files from a sketch folder. `FlexCAN_T4.hpp` includes them by the new names.
- They include `"FlexCAN_T4.hpp"` with quotes, so this copy is used and not an installed library.

The ISOBUS build doesn't use this folder. It uses the copy inside the AgIsoStack library.

When the AgIsoStack library is updated, compare its FlexCAN_T4 files with these and bring over any fixes.
