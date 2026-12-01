@{
    # Catalogo degli scenari del giro da proprietario (COLLAUDO1B). Solo dati: si legge con Import-PowerShellDataFile (Windows PowerShell 5.1).
    # Passo: Metodo, Percorso (dopo /v1/assistant), Attesi (codici), Corpo (JSON), Intestazioni (valore '' = tolta), Cattura (campi della risposta
    # da ricordare, riusabili come {nome}), Controlli (Presente, Uguale, Contiene, NonContiene, Vuoto, NonVuoto), Pulizia (gira sempre, anche dopo
    # un errore), Salta (motivo: passo mai eseguito), SaltaSe + MotivoSalta (codici che vogliono una prova del proprietario).
    Scenari = @(
        @{
            Id = 1; Titolo = 'Salute e stato'
            Passi = @(
                @{ Metodo = 'GET'; Percorso = '/health'; Attesi = @(200) }
                @{ Metodo = 'GET'; Percorso = '/status'; Attesi = @(200) }
            )
        }
        @{
            Id = 2; Titolo = 'Arresto di emergenza e ripresa con la modalità di prima'
            Passi = @(
                @{ Metodo = 'GET'; Percorso = '/autonomy'; Attesi = @(200); Cattura = @('mode') }
                @{ Metodo = 'PATCH'; Percorso = '/config'; Attesi = @(200); Corpo = @{ autonomy_mode = 'manual' } }
                @{ Metodo = 'GET'; Percorso = '/autonomy'; Attesi = @(200); Controlli = @(@{ Tipo = 'Uguale'; Proprieta = 'mode'; Valore = 'manual' }) }
                @{ Metodo = 'POST'; Percorso = '/emergency-stop'; Attesi = @(200); Controlli = @(@{ Tipo = 'Uguale'; Proprieta = 'active'; Valore = 'True' }) }
                @{ Metodo = 'GET'; Percorso = '/emergency-stop'; Attesi = @(200); Controlli = @(@{ Tipo = 'Uguale'; Proprieta = 'active'; Valore = 'True' }) }
                @{ Metodo = 'POST'; Percorso = '/working-memory'; Attesi = @(403); Corpo = @{ kind = 'preference'; preference_class = 'preferenza'; text = 'Prova durante lo stop' } }
                @{ Metodo = 'DELETE'; Percorso = '/emergency-stop'; Attesi = @(200); Pulizia = $true; SaltaSe = @(428); MotivoSalta = 'la ripresa chiede una prova del proprietario che qui non c''è' }
                @{ Metodo = 'GET'; Percorso = '/emergency-stop'; Attesi = @(200); Pulizia = $true; Controlli = @(@{ Tipo = 'Uguale'; Proprieta = 'active'; Valore = 'False' }) }
                @{ Metodo = 'GET'; Percorso = '/autonomy'; Attesi = @(200); Pulizia = $true; Controlli = @(@{ Tipo = 'Uguale'; Proprieta = 'mode'; Valore = 'manual' }) }
                @{ Metodo = 'PATCH'; Percorso = '/config'; Attesi = @(200); Pulizia = $true; Corpo = @{ autonomy_mode = '{mode}' } }
                @{ Metodo = 'GET'; Percorso = '/autonomy'; Attesi = @(200); Pulizia = $true; Controlli = @(@{ Tipo = 'Uguale'; Proprieta = 'mode'; Valore = '{mode}' }) }
            )
        }
        @{
            Id = 3; Titolo = 'Ricordi: crea, cerca, correggi, dimentica (archivio) e ripristina'
            Passi = @(
                @{ Metodo = 'POST'; Percorso = '/working-memory'; Attesi = @(201); Cattura = @('id'); Corpo = @{ kind = 'preference'; preference_class = 'preferenza'; text = 'Preferisco il te verde la mattina (prova del collaudo)' } }
                @{ Metodo = 'GET'; Percorso = '/memories/search?q=verde&mode=text'; Attesi = @(200); Controlli = @(@{ Tipo = 'Contiene'; Testo = '{id}' }) }
                @{ Metodo = 'PATCH'; Percorso = '/working-memory/{id}'; Attesi = @(200); Corpo = @{ text = 'Preferisco il te nero la mattina (prova del collaudo)' } }
                @{ Metodo = 'POST'; Percorso = '/memories/{id}/archive'; Attesi = @(200); Intestazioni = @{ 'X-Confirm-Id' = '{id}' }; Controlli = @(@{ Tipo = 'Uguale'; Proprieta = 'state'; Valore = 'archived' }) }
                @{ Metodo = 'GET'; Percorso = '/memories/archive'; Attesi = @(200); Controlli = @(@{ Tipo = 'Contiene'; Testo = '{id}' }) }
                @{ Metodo = 'POST'; Percorso = '/memories/{id}/restore'; Attesi = @(200) }
            )
        }
        @{
            Id = 4; Titolo = 'Permessi veri: scrittura della memoria spenta, poi riaccesa'
            Passi = @(
                @{ Metodo = 'GET'; Percorso = '/permissions'; Attesi = @(200); Controlli = @(@{ Tipo = 'Presente'; Proprieta = 'memory_write' }) }
                @{ Metodo = 'PATCH'; Percorso = '/permissions'; Attesi = @(200); Corpo = @{ memory_write = @{ state = 'off'; scope = @('*') } }; SaltaSe = @(428); MotivoSalta = 'cambiare un permesso chiede una prova del proprietario che qui non c''è' }
                @{ Metodo = 'POST'; Percorso = '/working-memory'; Attesi = @(403); Corpo = @{ kind = 'preference'; preference_class = 'preferenza'; text = 'Questo non deve essere salvato' }; Controlli = @(@{ Tipo = 'Contiene'; Testo = 'permesso di scrittura in memoria' }) }
                @{ Metodo = 'PATCH'; Percorso = '/permissions'; Attesi = @(200); Pulizia = $true; Corpo = @{ memory_write = @{ state = 'on'; scope = @('*') } }; SaltaSe = @(428); MotivoSalta = 'cambiare un permesso chiede una prova del proprietario che qui non c''è' }
                @{ Metodo = 'GET'; Percorso = '/permissions'; Attesi = @(200); Pulizia = $true; Controlli = @(@{ Tipo = 'Uguale'; Proprieta = 'memory_write.state'; Valore = 'on' }) }
            )
        }
        @{
            Id = 5; Titolo = 'Prova un permesso senza eseguirlo'
            Passi = @(
                @{ Metodo = 'GET'; Percorso = '/policies/simulate?permission=memory_write&origin=owner_command&risk=low'; Attesi = @(200); Controlli = @(@{ Tipo = 'Presente'; Proprieta = 'decision' }, @{ Tipo = 'NonVuoto'; Proprieta = 'reason_it' }) }
                @{ Metodo = 'GET'; Percorso = '/policies/simulate?permission=memory_write&origin=untrusted_content&risk=high'; Attesi = @(200); Controlli = @(@{ Tipo = 'Presente'; Proprieta = 'decision' }) }
            )
        }
        @{
            Id = 6; Titolo = 'Approvazioni e decisioni: elenco, nega e approva voci create dallo scenario'
            Passi = @(
                @{ Metodo = 'GET'; Percorso = '/config'; Attesi = @(200); Cattura = @('presence_mode') }
                @{ Metodo = 'PATCH'; Percorso = '/config'; Attesi = @(202); Cattura = @('approval_id'); Corpo = @{ presence_mode = '{presence_mode}' }; Intestazioni = @{ 'X-Ryzhuk-Origin-Type' = 'self_initiative'; 'X-Ryzhuk-Origin-Channel' = '' } }
                @{ Metodo = 'GET'; Percorso = '/decisions'; Attesi = @(200); Controlli = @(@{ Tipo = 'Contiene'; Testo = '{approval_id}' }) }
                @{ Metodo = 'GET'; Percorso = '/approvals'; Attesi = @(200); Controlli = @(@{ Tipo = 'Contiene'; Testo = '{approval_id}' }) }
                @{ Metodo = 'POST'; Percorso = '/approvals/{approval_id}/deny'; Attesi = @(200) }
                @{ Metodo = 'PATCH'; Percorso = '/config'; Attesi = @(202); Cattura = @('approval_id'); Corpo = @{ presence_mode = '{presence_mode}' }; Intestazioni = @{ 'X-Ryzhuk-Origin-Type' = 'self_initiative'; 'X-Ryzhuk-Origin-Channel' = '' } }
                @{ Metodo = 'POST'; Percorso = '/approvals/{approval_id}/approve'; Attesi = @(200); SaltaSe = @(428); MotivoSalta = 'approvare chiede una prova del proprietario che qui non c''è' }
            )
        }
        @{
            Id = 7; Titolo = 'Missioni: elenco e creazione di un piano da confermare'
            Passi = @(
                @{ Metodo = 'GET'; Percorso = '/missions'; Attesi = @(200) }
                @{ Metodo = 'POST'; Percorso = '/missions'; Attesi = @(422); Corpo = @{ goal = 'Prova del collaudo'; branch = 'prova'; repository_id = 'archivio-non-consentito'; budget_cap_eur = 5 } }
                @{ Metodo = 'POST'; Percorso = '/missions'; Attesi = @(201); Salta = 'creare una missione vera chiede un archivio git consentito e un agente di codice: non ci sono su questo assistente di prova' }
                @{ Metodo = 'POST'; Percorso = '/missions/{id}/approve'; Attesi = @(200); Salta = 'senza una missione creata non c''è nulla da confermare' }
            )
        }
        @{
            Id = 8; Titolo = 'Riepiloghi: mattino, settimana e il perché di una voce'
            Passi = @(
                @{ Metodo = 'GET'; Percorso = '/summary/morning'; Attesi = @(200) }
                @{ Metodo = 'GET'; Percorso = '/summary/week'; Attesi = @(200) }
                @{ Metodo = 'GET'; Percorso = '/config'; Attesi = @(200); Cattura = @('presence_mode') }
                @{ Metodo = 'PATCH'; Percorso = '/config'; Attesi = @(202); Cattura = @('approval_id'); Corpo = @{ presence_mode = '{presence_mode}' }; Intestazioni = @{ 'X-Ryzhuk-Origin-Type' = 'self_initiative'; 'X-Ryzhuk-Origin-Channel' = '' } }
                @{ Metodo = 'GET'; Percorso = '/explain/approval/{approval_id}'; Attesi = @(200) }
                @{ Metodo = 'POST'; Percorso = '/approvals/{approval_id}/deny'; Attesi = @(200); Pulizia = $true }
                @{ Metodo = 'GET'; Percorso = '/explain/mission/{id}'; Attesi = @(200); Salta = 'la missione dello scenario 7 non si può creare qui: il perché di una missione resta da provare sul PC' }
            )
        }
        @{
            Id = 9; Titolo = 'Registro delle azioni con filtri, senza voci di fiducia'
            Passi = @(
                @{ Metodo = 'GET'; Percorso = '/audit?limit=50'; Attesi = @(200); Controlli = @(@{ Tipo = 'Uguale'; Proprieta = 'ledger_verified'; Valore = 'True' }, @{ Tipo = 'NonVuoto'; Proprieta = 'entries' }, @{ Tipo = 'NonContiene'; Testo = '"action":"trust.' }) }
                @{ Metodo = 'GET'; Percorso = '/audit?action_prefix=memory.&limit=20'; Attesi = @(200); Controlli = @(@{ Tipo = 'NonContiene'; Testo = '"action":"trust.' }) }
                @{ Metodo = 'GET'; Percorso = '/audit?action_prefix=trust.&limit=20'; Attesi = @(200); Controlli = @(@{ Tipo = 'Vuoto'; Proprieta = 'entries' }) }
            )
        }
        @{
            Id = 10; Titolo = 'Fiducia: stato del filtro e delle zone'
            Passi = @(
                @{ Metodo = 'GET'; Percorso = '/trust/status'; Attesi = @(200); Controlli = @(@{ Tipo = 'Presente'; Proprieta = 'place' }, @{ Tipo = 'Presente'; Proprieta = 'level' }) }
                @{ Metodo = 'GET'; Percorso = '/trust/pending'; Attesi = @(200) }
            )
        }
        @{
            Id = 11; Titolo = 'Spesa: tetto e previsione'
            Passi = @(
                @{ Metodo = 'GET'; Percorso = '/budget'; Attesi = @(200) }
                @{ Metodo = 'GET'; Percorso = '/budget/usage'; Attesi = @(200) }
                @{ Metodo = 'GET'; Percorso = '/budget/model-caps'; Attesi = @(200) }
                @{ Metodo = 'POST'; Percorso = '/budget/spend-check'; Attesi = @(200); Corpo = @{ amount_eur = 1 }; Controlli = @(@{ Tipo = 'Presente'; Proprieta = 'decision' }) }
            )
        }
        @{
            Id = 12; Titolo = 'Chat: una domanda semplice al modello locale'
            Richiede = 'ModelloLocale'; MotivoSalta = 'nessun modello locale richiesto'
            Passi = @(
                @{ Metodo = 'POST'; Percorso = '/chat'; Attesi = @(200); Corpo = @{ text = 'Ciao, rispondi con una sola parola.' } }
            )
        }
    )
}
