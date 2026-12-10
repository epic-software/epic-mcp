namespace Epic.Mcp.Host;

/// <summary>
/// Serves workspace management within the native loopback shell.
/// </summary>
internal static class WorkspaceManagementUi
{
    /// <summary>
    /// Provides a labeled catalog, confirmation dialog and two announcement regions.
    /// </summary>
    internal const string Markup = """
        <section id="workspace-management" hidden aria-labelledby="workspaces-heading">
          <h2 id="workspaces-heading" tabindex="-1">Workspaces</h2>
          <p id="workspace-status" role="status"></p>
          <ul id="workspace-list"></ul>
          <dialog id="workspace-deletion" aria-labelledby="workspace-deletion-title" aria-describedby="workspace-deletion-description">
            <h2 id="workspace-deletion-title">Delete workspace?</h2>
            <p id="workspace-deletion-description">Epic permanently deletes this workspace and its stored data.</p>
            <div id="workspace-deletion-preview"></div>
            <p id="workspace-deletion-error" role="alert"></p>
            <div class="workspace-actions">
              <button id="workspace-deletion-cancel" type="button" autofocus>Cancel</button>
              <button id="workspace-deletion-confirm" type="button" class="workspace-destructive" disabled>Delete workspace</button>
            </div>
          </dialog>
        </section>
        """;

    /// <summary>
    /// Keeps the confirmation readable and its focus indicator visible.
    /// </summary>
    internal const string Styles = """
        #workspace-management { max-width: 46rem; margin-block: 1.5rem; }
        #workspace-management button { padding: .4rem .8rem; }
        #workspace-management button:focus-visible { outline: 2px solid currentColor; outline-offset: 3px; }
        #workspace-list { padding-inline-start: 1.5rem; }
        #workspace-list li { margin-block: .65rem; }
        #workspace-list button { margin-inline-start: .65rem; }
        #workspace-deletion { width: min(36rem, 85vw); max-height: 80vh; border: 1px solid; padding: 1.25rem; }
        #workspace-deletion::backdrop { background: rgb(0 0 0 / 55%); }
        #workspace-deletion-preview { overflow-wrap: anywhere; }
        .workspace-actions { display: flex; flex-wrap: wrap; gap: .75rem; justify-content: flex-end; }
        button.workspace-destructive:not(:disabled) { background: #991b1b; border: 1px solid #991b1b; color: white; }
        button.workspace-destructive:focus-visible { outline-color: #991b1b; }
        """;

    /// <summary>
    /// Ties approval to the open dialog and reconciles ambiguous responses against the catalog.
    /// </summary>
    internal const string Script = """
        const workspacePanel = document.querySelector('#workspace-management');
        const workspaceList = document.querySelector('#workspace-list');
        const workspaceStatus = document.querySelector('#workspace-status');
        const workspaceDialog = document.querySelector('#workspace-deletion');
        const deleteTitle = document.querySelector('#workspace-deletion-title');
        const deletePreview = document.querySelector('#workspace-deletion-preview');
        const deleteError = document.querySelector('#workspace-deletion-error');
        const cancelDelete = document.querySelector('#workspace-deletion-cancel');
        const confirmDelete = document.querySelector('#workspace-deletion-confirm');
        const workspaceNames = new Map();
        let workspaceHeaders;
        let selection;
        let deleting = false;

        async function workspaceRequest(path, body) {
          const options = { headers: workspaceHeaders };
          if (body !== undefined) Object.assign(options, { method: 'POST', body: JSON.stringify(body) });
          const response = await fetch('/api/workspaces' + path, options);
          if (!response.ok) {
            const failure = await response.json().catch(() => undefined);
            const error = new Error(failure?.message || 'Epic could not process the workspace request.');
            error.status = response.status;
            throw error;
          }
          return response.json();
        }

        async function loadWorkspaceManagement(headers) {
          workspaceHeaders = headers;
          try {
            renderWorkspaceList(await workspaceRequest(''));
            workspacePanel.hidden = false;
          } catch (error) {
            workspacePanel.hidden = true;
            if (![401, 403, 404].includes(error.status)) {
              document.querySelector('#status').textContent = error.message;
            }
          }
        }

        function renderWorkspaceList(catalog) {
          const pending = new Map(catalog.pending.map(item => [item.workspaceId, item]));
          workspaceList.replaceChildren();
          for (const workspace of catalog.workspaces) {
            workspaceNames.set(workspace.id, workspace.name);
            if (pending.has(workspace.id)) continue;
            const row = document.createElement('li');
            row.textContent = workspace.name;
            if (catalog.canDelete) {
              const button = rowAction(row, 'Delete workspace', () => void previewWorkspaceDeletion(workspace));
              button.setAttribute('aria-label', 'Delete workspace ' + workspace.name);
            }
            workspaceList.append(row);
          }
          for (const operation of pending.values()) {
            const row = document.createElement('li');
            const name = workspaceNames.get(operation.workspaceId) || operation.workspaceId;
            row.textContent = name + (operation.committed ? ' - checkout cleanup pending' : ' - deletion in progress or awaiting recovery');
            rowAction(row, 'Retry recovery', () => void retryWorkspaceRecovery(operation));
            workspaceList.append(row);
          }
          if (workspaceList.childElementCount === 0) {
            const row = document.createElement('li');
            row.textContent = 'No workspaces are available.';
            workspaceList.append(row);
          }
        }

        function rowAction(row, label, action) {
          const button = document.createElement('button');
          button.type = 'button';
          button.textContent = label;
          button.addEventListener('click', action);
          row.append(button);
          return button;
        }

        async function previewWorkspaceDeletion(workspace) {
          const request = { workspace };
          selection = request;
          deleteTitle.textContent = 'Delete ' + workspace.name + '?';
          deleteError.textContent = '';
          deletePreview.textContent = 'Checking workspace data and managed checkouts...';
          confirmDelete.disabled = true;
          workspaceDialog.showModal();
          cancelDelete.focus();
          try {
            const preview = await workspaceRequest('/' + workspace.id + '/deletion/preview', {});
            if (selection !== request) return;
            deletePreview.replaceChildren();
            appendPreviewList('Epic records', Object.entries(preview.counts).map(([key, count]) => key.replace(/([a-z])([A-Z])/g, '$1 $2') + ': ' + count));
            appendPreviewList('Managed checkout folders', preview.managedPaths);
            appendPreviewList('Local Git work that will be lost', preview.localWork);
            if (preview.blocker) deleteError.textContent = preview.blocker;
            request.receipt = preview.receipt;
            confirmDelete.disabled = !request.receipt;
          } catch (error) {
            if (selection === request) {
              deletePreview.replaceChildren();
              deleteError.textContent = error.message;
            }
          }
        }

        function appendPreviewList(heading, values) {
          if (values.length === 0) return;
          const title = document.createElement('h3');
          title.textContent = heading;
          const list = document.createElement('ul');
          for (const value of values) {
            const row = document.createElement('li');
            row.textContent = value;
            list.append(row);
          }
          deletePreview.append(title, list);
        }

        cancelDelete.addEventListener('click', () => workspaceDialog.close());
        workspaceDialog.addEventListener('cancel', event => { if (deleting) event.preventDefault(); });
        workspaceDialog.addEventListener('close', () => { selection = undefined; });
        confirmDelete.addEventListener('click', async () => {
          if (deleting || !selection?.receipt) return;
          const { workspace, receipt } = selection;
          deleting = true;
          confirmDelete.disabled = true;
          cancelDelete.disabled = true;
          deleteError.textContent = '';
          confirmDelete.textContent = 'Deleting...';
          try {
            const outcome = await workspaceRequest('/' + workspace.id + '/deletion', { receipt });
            workspaceDialog.close();
            await refreshWorkspaceList();
            workspaceStatus.textContent = outcome.cleanupPending
              ? workspace.name + ' was removed. ' + (outcome.cleanupError || 'Managed checkout cleanup is still pending.')
              : workspace.name + ' was deleted.';
            focusWorkspaceList();
          } catch (error) {
            const catalog = await refreshWorkspaceList();
            if (catalog && !catalog.workspaces.some(item => item.id === workspace.id)) {
              workspaceDialog.close();
              workspaceStatus.textContent = catalog.pending.some(item => item.workspaceId === workspace.id)
                ? workspace.name + ' was removed. Managed checkout cleanup is still pending.'
                : workspace.name + ' is no longer available.';
              focusWorkspaceList();
            } else {
              deleteError.textContent = error.message;
            }
          } finally {
            deleting = false;
            cancelDelete.disabled = false;
            if (workspaceDialog.open) cancelDelete.focus();
            confirmDelete.textContent = 'Delete workspace';
          }
        });

        async function refreshWorkspaceList() {
          try {
            const catalog = await workspaceRequest('');
            renderWorkspaceList(catalog);
            return catalog;
          } catch (error) {
            workspaceStatus.textContent = error.message;
          }
        }

        async function retryWorkspaceRecovery(operation) {
          try {
            const result = await workspaceRequest('/' + operation.workspaceId + '/deletion', { operationId: operation.operationId });
            workspaceStatus.textContent = result.cleanupPending
              ? result.cleanupError || 'Managed checkout cleanup is still pending.'
              : 'Workspace deletion completed.';
          } catch (error) {
            workspaceStatus.textContent = error.message;
          }
          await refreshWorkspaceList();
          focusWorkspaceList();
        }

        function focusWorkspaceList() {
          (workspaceList.querySelector('button') || document.querySelector('#workspaces-heading')).focus();
        }
        """;
}
