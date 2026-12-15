# Deploying HomeStudio

The API and its Postgres database run on Railway. The Blazor front end runs on Firebase Hosting (project `homestudio-9116e`).

## 1. API and database on Railway

1. In Railway, create a project (or open the existing one) and add a **PostgreSQL** database.
2. Add a service from this GitHub repo. Railway finds the `Dockerfile` in the repo root and builds the API from it.
3. In the API service's **Variables**, add a reference to the database's URL and the emails allowed to sign in:
   - `DATABASE_URL` = `${{Postgres.DATABASE_URL}}`
   - `AllowedEmails__0` = the first allowed Google email (add `AllowedEmails__1` and so on for more)
     Everyone on this list is family: they share the Family project and nothing else. The first
     person to sign in gets the business projects and wiki; people who join later start without them.

   The API turns that `postgres://` URL into a connection string itself. (Setting `ConnectionStrings__DefaultConnection` instead also works and takes priority.)
4. Under **Settings > Networking**, generate a public domain for the API.
5. Deploy. On startup the API applies the EF Core migrations, so the `Users` table is created automatically.
6. Check `https://<your-api-domain>/health` returns `Healthy`.

Railway sets `PORT`; the API listens on it.

## 2. Front end on Firebase Hosting

1. Put the API's public address in `HomeStudio.Client/wwwroot/appsettings.json` as `ApiBaseUrl` (it currently points at `home-studio-production.up.railway.app`).
2. Publish and deploy:

   ```bash
   cd HomeStudio.Client
   dotnet publish -c Release -o publish
   firebase login
   firebase deploy --only hosting
   ```

3. In the Firebase console, under **Authentication > Settings > Authorized domains**, make sure the Hosting domains (`homestudio-9116e.web.app` and `homestudio-9116e.firebaseapp.com`) and any custom domain are listed, and that Google is enabled as a sign-in provider.

## 3. Try it

Open the Hosting address, go to **Login** and sign in with Google. The first sign-in with an allowed, verified email creates your user, and the page shows "Logged in!". Any other account gets a 403.

## Logs

- Locally the API writes one readable line per entry; on Railway it writes one JSON line per entry, which the service's **Logs** tab can filter (for example `@level:error`).
- Every request gets one line with its method, path, status and time taken (`/health` is left out). Unhandled errors are logged with their stack trace, and the error response carries a `traceId` to search for.
- To see more for a while, set `Logging__LogLevel__Default` = `Debug` in the API service's **Variables**, and remove it afterwards.

## Notes

- CORS currently allows any origin. Once the front end's address is fixed, narrow it to that address in `Program.cs`.
- Bootstrap now loads from the jsDelivr CDN, because `wwwroot/lib/bootstrap` is gitignored.
