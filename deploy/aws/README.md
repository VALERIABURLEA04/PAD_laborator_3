# BookCatalog smart-proxy pe AWS ECS Fargate

Aceste șabloane păstrează arhitectura ramurii `smart-proxy`: `gateway`, `discovery`, `redis`, trei API-uri și serviciul `sync`. Un Application Load Balancer public trimite cererile la gateway. Nginx rămâne în configurația locală. Fiecare API folosește o bază MongoDB Atlas proprie, iar `sync` propagă schimbările între ele.

## Atlas și rețea

Pentru demo se poate folosi un singur cluster Atlas cu bazele logice `bookcatalog1`, `bookcatalog2`, `bookcatalog3` și același URI în cele trei secrete. Aceasta păstrează separarea logică, dar nu oferă trei servere independente. Pentru separare fizică, folosește trei deploymenturi Atlas și trei URI-uri. Utilizatorii MongoDB trebuie să aibă drept de citire/scriere în bazele folosite.

Task-urile ECS se plasează în subrețele private cu ieșire stabilă spre Atlas, de exemplu prin NAT Gateway cu Elastic IP. Adaugă IP-ul de ieșire în Atlas IP Access List. Sunt necesare conexiuni și către ECR, Secrets Manager și CloudWatch Logs. Configurează security groups pentru traficul necesar: ALB → gateway:8080; gateway → API/discovery/redis; API → discovery/redis/Atlas; sync → Redis/Atlas.

## Resurse AWS

1. Creează cluster ECS Fargate, namespace privat Cloud Map `bookcatalog.internal` și log group `/ecs/bookcatalog`.
2. Creează ECR repositories `bookcatalog-api`, `bookcatalog-gateway`, `bookcatalog-discovery`, `bookcatalog-seed`.
3. Creează în Secrets Manager trei secrete cu URI-urile Atlas și unul cu tokenul de administrare a gateway-ului. Rolul ECS task execution trebuie să poată citi secretele și scrie loguri.
4. Creează un ALB HTTPS cu target group de tip IP, port 8080, health check `/gateway/ready`, către gateway. Limitează accesul la dashboard sau protejează-l prin autentificare la ALB. Tokenul din aplicație protejează acțiunile de administrare, nu afișarea statisticilor.

Aceste resurse pot genera costuri continue, inclusiv NAT Gateway și ALB. Configurează un AWS Budget înainte de lansare.

## Build și task definitions

Workflow-ul `.github/workflows/aws-images.yml` construiește imaginile în GitHub Actions. Configurează `vars.AWS_REGION` și `secrets.AWS_DEPLOY_ROLE_ARN`, cu rol OIDC autorizat să publice în ECR. Rulează workflow-ul din noua ramură și folosește SHA-ul commitului ca `IMAGE_TAG`.

Setează variabilele `AWS_ACCOUNT_ID`, `AWS_REGION`, `IMAGE_TAG`, `ECS_EXECUTION_ROLE_ARN`, `ATLAS_URI_1_SECRET_ARN`, `ATLAS_URI_2_SECRET_ARN`, `ATLAS_URI_3_SECRET_ARN`, `GATEWAY_ADMIN_TOKEN_SECRET_ARN`, apoi rulează `node deploy/aws/render-tasks.mjs`. JSON-urile completate apar în `deploy/aws/rendered/`. Înregistrează task definitions prin consola ECS sau `aws ecs register-task-definition --cli-input-json file://...`.

Pornește câte un serviciu ECS cu `desired count = 1` pentru `redis`, `discovery`, `api1`, `api2`, `api3`, `sync`, `gateway`. Asociază Cloud Map numele `redis`, `discovery`, `api1`, `api2`, `api3`, `gateway` cu serviciile respective. `sync` nu are nevoie de endpoint. Redis și Discovery pot porni primele. API-urile se reînregistrează automat dacă Discovery nu era disponibil la pornire.

Rutele de control Docker/Kubernetes sunt dezactivate în ECS prin `Gateway__Orchestrator=none`. În dashboard, lista de containere este goală; gestionează instanțele din consola ECS. `Gateway__AdminToken` vine din Secrets Manager și se cere la acțiunile administrative. API-ul cărților nu cere acest token.

`sync` primește cele trei URI-uri Atlas ca secrete proprii în `Sync__Targets`. API-urile nu publică URI-urile în Discovery. În Docker Compose și Kubernetes, modul existent de descoperire dinamică rămâne disponibil.

## Seed și verificare

Rulează `seed.task.json` ca task unic după ce Atlas este accesibil. Scriptul populează `bookcatalog1`; `sync` copiază apoi datele în celelalte două baze. Repetarea seed-ului nu dublează cărțile cu ID-urile fixe din script. Verifică în CloudWatch mesajul `Seed complete` și apoi `GET /gateway/databases`.

Verifică prin ALB: `/gateway/ready`, `GET /api/books`, POST/GET/PUT/DELETE `/api/books`, apoi GET repetat pentru `X-Cache: MISS` și `HIT`. Pentru round robin, trimite GET-uri cu `Cache-Control: no-cache` și urmărește `X-Api-Instance`. Pentru acces direct la API-uri, folosește un client din VPC și adresele private `http://api1.bookcatalog.internal:8080` etc. DNS-ul privat nu este accesibil direct de pe laptop.

Șabloanele necesită resursele AWS și Atlas de mai sus. După configurarea inițială, actualizările se fac automat prin proiectul AWS CodeBuild, după `buildspec.yml` din rădăcina repository-ului: la fiecare push pe `aws-ecs-atlas` rulează testele, iar doar dacă trec se construiesc imaginile și se actualizează serviciile ECS. GitHub Actions (`.github/workflows/ci-cd.yml`) rulează aceleași teste și publică dashboard-ul pe GitHub Pages.
