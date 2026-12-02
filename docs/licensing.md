# Dependencies and licenses

All NuGet dependencies are free and open source: MIT, except Npgsql (the .NET Postgres driver) and its EF Core provider, which use the permissive, MIT-like [PostgreSQL License](https://opensource.org/license/postgresql). The web UI ships only MIT and ISC packages (React, Lucide's icons, and `uqr`, which draws styled QR codes in the browser, whose ISC licence is functionally the same as MIT); it's styled with Tailwind CSS (MIT), which runs at build time. Its build and test tools use other common open-source licenses (Apache-2.0, ISC, BSD, and MPL-2.0 for Vite's CSS minifier, lightningcss), none of which reach users. CI enforces both. Run the same checks locally:

```bash
python3 scripts/check-packages.py                              # NuGet, after dotnet restore
node scripts/check-npm-licenses.mjs web/package-lock.json     # npm
```

Allowed licenses are MIT, Apache-2.0 and PostgreSQL, set in `ALLOWED_LICENSES` in the script.

## License

Ovi is free software under the [GNU Affero General Public License v3.0](https://github.com/goldi0002/ovi/blob/main/LICENSE) (AGPL-3.0-only).

You can use, change and share it. If you run a modified Ovi as a network service, the AGPL requires you to offer its users the source of your version. Ovi links to its source from Settings → About and the FAQ, so point those links (`web/src/components/SettingsDialog.tsx`, `web/src/components/Faq.tsx`, `web/index.html`, `web/public/llms.txt`) at your own repository.

All of Ovi's dependencies use permissive licences (MIT, Apache-2.0, ISC, PostgreSQL), which are compatible with the AGPL.
