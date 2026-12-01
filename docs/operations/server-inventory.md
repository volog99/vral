# Inventario iniziale dei server Hetzner (sola lettura)

Obiettivo: raccogliere informazioni sufficienti per decidere i ruoli dei due server senza interrompere progetti esistenti.

Target confermati dall'utente:
- A: `37.27.191.255`
- B: `65.109.225.114`

## Regole di sicurezza

- Eseguire solo i comandi di lettura elencati qui sotto.
- Non installare o aggiornare pacchetti; non modificare firewall, DNS, utenti, servizi o file.
- Non riavviare o arrestare processi e servizi.
- Non stampare né condividere file `.env`, credenziali, token, chiavi private, configurazioni complete dei container o contenuti dei database.
- Se un comando richiede privilegi non disponibili, saltarlo; non modificare i permessi per eseguirlo.
- I ruoli staging/produzione restano non assegnati finché l'inventario non è stato esaminato.

## Raccolta da Windows PowerShell

Sostituire `UTENTE_SSH` con il nome utente già autorizzato. Usare la chiave SSH già configurata sul PC; non incollarla in chat.

Eseguire prima sul server A e poi sul server B, sostituendo l'indirizzo:

```powershell
ssh UTENTE_SSH@37.27.191.255
```

Una volta connessi, eseguire i seguenti comandi, uno per volta:

```sh
printf '\n=== HOST ===\n'
hostname
hostnamectl 2>/dev/null || true
printf '\n=== OS ===\n'
cat /etc/os-release
printf '\n=== UPTIME ===\n'
uptime
printf '\n=== CPU / MEMORY ===\n'
nproc
free -h
printf '\n=== FILESYSTEM ===\n'
df -hT
lsblk -o NAME,SIZE,TYPE,FSTYPE,MOUNTPOINTS
printf '\n=== RUNNING SERVICES ===\n'
systemctl --type=service --state=running --no-pager 2>/dev/null || true
printf '\n=== LISTENING PORTS ===\n'
ss -lnt 2>/dev/null || true
printf '\n=== CONTAINERS (if installed) ===\n'
docker ps --format 'table {{.Names}}\t{{.Image}}\t{{.Status}}\t{{.Ports}}' 2>/dev/null || true
docker compose ls 2>/dev/null || true
podman ps --format 'table {{.Names}}\t{{.Image}}\t{{.Status}}\t{{.Ports}}' 2>/dev/null || true
printf '\n=== WEB / REVERSE PROXY PROCESS CHECK ===\n'
systemctl is-active nginx apache2 caddy traefik docker 2>/dev/null || true
```

Uscire con `exit` e ripetere per il secondo server.

## Informazioni da riportare

Condividere l'output non sensibile relativo a:
- hostname e sistema operativo;
- uptime, CPU, RAM e spazio disco;
- servizi attivi;
- porte in ascolto;
- nomi, immagini, stato e porte dei container, se presenti.

Oscurare IP privati, nomi di clienti/progetti riservati e qualsiasi dato che possa identificare utenti. Non condividere password, token, chiavi, variabili d'ambiente o file di configurazione completi.

## Come assegneremo i ruoli

Non assegnare automaticamente A a staging e B a produzione. Dopo aver confrontato l'inventario, scegliere i ruoli in base a:
1. servizi/progetti già presenti e rischio di interferenza;
2. RAM, CPU e disco realmente disponibili;
3. esposizione pubblica e porte in ascolto;
4. backup e possibilità di recupero;
5. separazione tra test e servizi usati dai clienti.

La prima verifica tramite l'assistente locale resta:

```powershell
dotnet run --project src/Ryzhuk.Assistant.Host -- infra credential status
dotnet run --project src/Ryzhuk.Assistant.Host -- infra preflight
```

Il preflight verifica credenziali e inventario Hetzner tramite le capability esistenti; non sostituisce l'ispezione SSH dei servizi in esecuzione. Per ora, la capability SSH dell'assistente è documentata come sola lettura e non esegue comandi shell arbitrari.
