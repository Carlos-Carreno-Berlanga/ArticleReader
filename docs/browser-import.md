# Import text from a page open in your browser

Use this when the article is readable in your own browser but the Article Reader server cannot retrieve it. The bookmarklet reads the page currently open in that browser and copies the visible article text to your clipboard. It does not send cookies, credentials, or page data anywhere.

## Set up the bookmarklet

1. Create a browser bookmark named **Copy article text**.
2. Edit the bookmark and set its URL/location to the complete one-line script below.
3. Open an article you are authorized to read and let its text finish loading.
4. Click the bookmarklet. It copies text from an article/main content element, falling back to the page body if none is found.
5. Return to Article Reader, submit the original URL if needed, then paste the copied text into **Save text you can access**. Add the title and save.

```javascript
javascript:(async()=>{const selectors='[itemprop="articleBody"],article,main,[role="main"]';const nodes=[...document.querySelectorAll(selectors)].map(e=>({e,t:(e.innerText||'').trim()})).filter(x=>x.t.length>200).sort((a,b)=>b.t.length-a.t.length);const text=(nodes[0]?.e||document.body)?.innerText?.replace(/\n{3,}/g,'\n\n').trim();if(!text){alert('No page text was found.');return}try{await navigator.clipboard.writeText(text);alert('Article text copied. Paste it into Article Reader.')}catch{prompt('Copy the article text below, then paste it into Article Reader:',text)}})();
```

This is a user-triggered import from the page already open in your browser. It does not change the server fetcher or bypass a publisher restriction. Review the copied text before saving it.
