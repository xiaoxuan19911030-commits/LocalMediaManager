declare namespace chrome {
  namespace runtime {
    const id: string | undefined
    const lastError: { message?: string } | undefined
    function getManifest(): { version: string; name: string }
    function sendMessage(message: unknown, callback?: (response: any) => void): void
    const onInstalled: { addListener(cb: () => void): void }
    const onStartup: { addListener(cb: () => void): void } | undefined
    const onMessage: {
      addListener(
        cb: (message: any, sender: unknown, sendResponse: (response?: any) => void) => boolean | void,
      ): void
    }
  }
  namespace storage {
    const local: {
      get(keys: string | string[]): Promise<Record<string, any>>
      set(items: Record<string, any>): Promise<void>
    }
    const onChanged: {
      addListener(cb: (changes: Record<string, { oldValue?: any; newValue?: any }>, areaName: string) => void): void
    } | undefined
  }
  namespace cookies {
    interface Cookie {
      name: string
      value: string
      domain?: string
      path?: string
    }
    function getAll(details: { url?: string; domain?: string }): Promise<Cookie[]>
  }
  namespace tabs {
    interface Tab {
      id?: number
      url?: string
    }
    function query(queryInfo: { active?: boolean; currentWindow?: boolean; url?: string | string[] }): Promise<Tab[]>
    function create(createProperties: { url: string }): Promise<Tab>
    function sendMessage(tabId: number, message: unknown, callback?: (response?: any) => void): void
  }
  namespace scripting {
    function executeScript(injection: {
      target: { tabId: number; allFrames?: boolean }
      files: string[]
    }): Promise<unknown[]>
  }
  namespace contextMenus {
    function removeAll(callback?: () => void): void
    function create(createProperties: { id: string; title: string; contexts: string[] }): void
    const onClicked: {
      addListener(cb: (info: { menuItemId: string | number; selectionText?: string }) => void): void
    } | undefined
  }
}
